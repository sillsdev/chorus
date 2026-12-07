using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using Chorus.Properties;
using Chorus.Utilities;
using SIL.Progress;

namespace Chorus.VcsDrivers.Mercurial
{
	/// <summary>
	/// The transport for <see cref="HgTransportKind.ResumableWholeBundle"/>: <see cref="HgResumeTransport"/>
	/// with a pull that fetches the bundle in as few requests as the server allows, each streamed into the
	/// bundle file as it arrives, rather than in chunks sized to finish inside the timeout. Push, and
	/// everything else, is the base class's.
	/// </summary>
	public class HgResumeWholeBundleTransport : HgResumeTransport
	{
		private readonly IStreamingApiServer _streamingApiServer;

		public HgResumeWholeBundleTransport(HgRepository repo, string targetLabel, IStreamingApiServer apiServer, IProgress progress)
			: base(repo, targetLabel, apiServer, progress)
		{
			_streamingApiServer = apiServer;
		}

		/// <remarks>
		/// Everything outside the download loop is as <see cref="HgResumeTransport.Pull(string[])"/> has it;
		/// keep the two in step.
		/// </remarks>
		public override bool Pull(string[] baseRevisions)
		{
			var tipRevision = _repo.GetTip();
			var localTip = "0";
			string errorMessage;
			if (tipRevision != null)
			{
				localTip = tipRevision.Number.Hash;
			}

			if (baseRevisions.Length == 0)
			{
				errorMessage = "Pull failed: No base revision.";
				_progress.WriteError(errorMessage);
				throw new HgResumeOperationFailed(errorMessage);
			}

			var bundleHelper = new PullStorageManager(PathToLocalStorage, GetBundleIdFilenameBase("pull", baseRevisions, localTip));
			var req = new HgResumeApiParameters
					  {
						  RepoId = _apiServer.ProjectId,
						  BaseHashes = baseRevisions,
						  TransId = bundleHelper.TransactionId
					  };
			int bundleSize = 0; // as last reported by the server; it grows while the server is still making the bundle
			var reporter = new PullProgressReporter(_progress);
			bool firstData = true;
			bool retryLoop;

			_progress.ProgressIndicator.Initialize();
			do
			{
				if (_progress.CancelRequested)
				{
					throw new UserCancelledException();
				}
				retryLoop = false;
				// Each request picks up from the end of what is on disk already: what an earlier run left
				// behind, or what arrived before the last request was cut off.
				req.StartOfWindow = bundleHelper.StartOfWindow;
				req.ChunkSize = ChunkSizeToAskFor(req.StartOfWindow, bundleSize);
				var response = PullBundle(req, bundleHelper, reporter);
				if (response.BundleSize > bundleSize)
				{
					bundleSize = response.BundleSize;
				}
				if (response.Status == PullStatus.Unauthorized)
				{
					throw new UnauthorizedAccessException();
				}
				if (response.Status == PullStatus.NotAvailable)
				{
					_progress.ProgressIndicator.Initialize();
					_progress.ProgressIndicator.Finish();
					return false;
				}
				if (response.Status == PullStatus.Timeout)
				{
					_progress.WriteWarning("Pull operation timed out.  Retrying...");
					retryLoop = true;
					continue;
				}
				if (response.Status == PullStatus.NoChange)
				{
					_progress.WriteMessage("No changes");
					bundleHelper.Cleanup();
					_progress.ProgressIndicator.Initialize();
					_progress.ProgressIndicator.Finish();
					return false;
				}
				if (response.Status == PullStatus.InProgress)
				{
					_progress.WriteStatus("Preparing data on server");
					retryLoop = true;
					// The reply doesn't say how far the server has got, so probe again: a request for the rest
					// would wait out the server's whole poll every time, however much the bundle had grown.
					bundleSize = 0;
					// advance the progress bar 2% to show that something is happening
					_progress.ProgressIndicator.PercentCompleted = _progress.ProgressIndicator.PercentCompleted + 2;
					continue;
				}
				if (response.Status == PullStatus.InvalidHash)
				{
					// this should not happen...but sometimes it gets into a state where it remembers the wrong basehash of the server (CJH Feb-12)
					retryLoop = true;
					_progress.WriteVerbose("Invalid basehash response received from server... clearing cache and retrying");
					req.BaseHashes = GetHashStringsFromRevisions(GetCommonBaseHashesWithRemoteRepo(false));
					continue;
				}
				if (response.Status == PullStatus.Fail)
				{
					// Whatever arrived before the failure is in the bundle file, so the retry carries on from there.
					_progress.WriteWarning("Pull failed after receiving {0}.  Retrying...", GetHumanReadableByteSize(bundleHelper.StartOfWindow));
					retryLoop = true;
					continue;
				}
				if (response.Status == PullStatus.Reset)
				{
					retryLoop = true;
					bundleHelper.Reset();
					bundleSize = 0; // the server will make the bundle afresh
					_progress.WriteVerbose("Server's bundle cache has expired.  Restarting pull...");
					continue;
				}

				if (firstData)
				{
					firstData = false;
					if (req.StartOfWindow != 0)
					{
						string message = String.Format("Resuming pull operation at {0} received", GetHumanReadableByteSize(req.StartOfWindow));
						_progress.WriteVerbose(message);
					}
				}

				// The data went straight into the bundle file as it arrived, so there is nothing to store here.
				reporter.Report(bundleHelper.StartOfWindow, bundleSize);
			} while (bundleHelper.StartOfWindow < bundleSize || retryLoop);

			if (_repo.Unbundle(bundleHelper.BundlePath))
			{
				_progress.WriteMessage("Pull operation completed successfully");
				_progress.ProgressIndicator.Finish();
				_progress.WriteMessage("Finished Receiving");
				bundleHelper.Cleanup();
				var response = FinishPull(req.TransId);
				if (response == PullStatus.Reset)
				{
					/* Calling Pull recursively to finish up another pull will mess up the ProgressIndicator.  This case is
					// rare enough that it's not worth trying to get the progress indicator working for a recursive Pull()
					*/
					_progress.WriteMessage("Remote repo has changed.  Initiating additional pull operation");
					GetCommonBaseHashesWithRemoteRepo(false); //Rebuild cache with current server information
					return Pull();
				}

				LastKnownCommonBases = new List<Revision>(_repo.BranchingHelper.GetBranches());
				return true;
			}
			_progress.WriteError("Received all data but local unbundle operation failed or resulted in multiple heads!");
			_progress.ProgressIndicator.Finish();
			bundleHelper.Cleanup();
			errorMessage = "Pull operation failed";
			_progress.WriteError(errorMessage);
			throw new HgResumeOperationFailed(errorMessage);
		}

		/// <summary>
		/// How much to ask for in the next pullBundleChunk request, given the bundle size the server last
		/// reported (0 if it has not yet, or if it has since answered "in progress"). The server answers a
		/// request at once when it can satisfy it from the bundle file as it stands; otherwise, while it is
		/// still making the bundle, it waits up to 14 seconds before answering "in progress" (a bundle it has
		/// finished is served whole, at once). So: with nothing known yet, ask for a single byte, which the
		/// server can hand over as soon as the bundle file has started, and which brings back its size so
		/// far; while the server has more than we do, ask for all of that but the last byte, which it serves
		/// at once even while still adding to the file; once we have caught up, ask for the rest of the
		/// bundle in one go. If the bundle is finished that is one streamed response, and if not, this is
		/// where waiting for the server is unavoidable.
		/// </summary>
		internal static int ChunkSizeToAskFor(int offset, int lastReportedBundleSize)
		{
			if (lastReportedBundleSize > offset + 1)
			{
				return lastReportedBundleSize - offset - 1;
			}
			if (lastReportedBundleSize == 0)
			{
				return ProbeChunkSize;
			}
			return RestOfBundleChunkSize(offset);
		}

		private const int ProbeChunkSize = 1;

		/// <summary>
		/// The chunkSize to ask for so that one pullBundleChunk response carries everything after
		/// <paramref name="offset"/>: the server sends the smaller of chunkSize and what is left of the
		/// bundle. The sum offset + chunkSize is kept within int because the server works it out in 32 bits
		/// (to decide whether a bundle it is still building already has enough to serve the request from);
		/// if it wrapped negative, the server would hand out pieces of the unfinished bundle.
		/// Note that the server reads the whole response into memory before sending it, so this holds a
		/// copy of the bundle on the server for as long as the download takes; cap the result here if that
		/// becomes a problem, since the rest of the pull works the same for any size.
		/// </summary>
		private static int RestOfBundleChunkSize(int offset)
		{
			return int.MaxValue - offset;
		}

		/// <summary>
		/// One pullBundleChunk request for the bundle from request.StartOfWindow on, written into the bundle
		/// file as it arrives. If the connection is lost part-way, the bytes that did arrive stay in the file
		/// and the status is Fail (or Timeout), so the caller's next request picks up from the new end of the
		/// file rather than from where this one started.
		/// </summary>
		private PullResponse PullBundle(HgResumeApiParameters request, PullStorageManager bundleHelper, PullProgressReporter reporter)
		{
			using var activity = LibChorusActivitySource.Value.StartActivity();
			activity?.TagResumableParameters("pull", request);

			var pullResponse = new PullResponse(PullStatus.Fail);
			int offset = request.StartOfWindow;
			bool probe = request.ChunkSize == ProbeChunkSize; // its one byte says nothing worth a progress report
			try
			{
				HgResumeApiResponse response;
				using (var bundleFile = bundleHelper.OpenForWritingAt(offset))
				{
					response = _streamingApiServer.Execute("pullBundleChunk", request, bundleFile,
						(received, bodyLength) =>
						{
							// one request can take the whole download, so cancelling can't wait for the next one;
							// what has arrived stays in the bundle file for the next pull to resume from
							if (_progress.CancelRequested)
							{
								throw new UserCancelledException();
							}
							// the body is the bundle from the offset to (at least) the end the server had
							// when it answered, so its length tells us that much about the bundle's size
							// even if the transfer is cut short
							if (bodyLength >= 0)
							{
								pullResponse.BundleSize = (int) Math.Max(pullResponse.BundleSize, offset + bodyLength);
							}
							if (!probe)
							{
								reporter.Report(offset + received, pullResponse.BundleSize);
							}
						},
						TimeoutInSeconds);
				}
				if (response == null)
				{
					_progress.WriteVerbose("API REQ: {0} Timeout", _apiServer.Url);
					pullResponse.Status = PullStatus.Timeout;
					return pullResponse;
				}
				/* API returns the following HTTP codes:
				 * 200 OK (SUCCESS)
				 * 304 Not Modified (NOCHANGE)
				 * 400 Bad Request (FAIL, UNKNOWNID)
				 */
				_progress.WriteVerbose("API REQ: {0} RSP: {1} in {2}ms", _apiServer.Url, response.HttpStatus, response.ResponseTimeInMilliseconds);
				if (response.ResumableResponse.HasNote)
				{
					_progress.WriteMessage(String.Format("Server replied: {0}", response.ResumableResponse.Note));
				}

				if (response.HttpStatus == HttpStatusCode.ServiceUnavailable && response.Content.Length > 0)
				{
					var msg = String.Format("Server temporarily unavailable: {0}",
											Encoding.UTF8.GetString(response.Content));
					_progress.WriteError(msg);
					pullResponse.Status = PullStatus.NotAvailable;
					return pullResponse;
				}
				if (response.HttpStatus == HttpStatusCode.NotModified)
				{
					pullResponse.Status = PullStatus.NoChange;
					return pullResponse;
				}
				if (response.HttpStatus == HttpStatusCode.Accepted)
				{
					pullResponse.Status = PullStatus.InProgress;
					return pullResponse;
				}

				// bundle data pulled OK (it is already in the bundle file)
				if (response.HttpStatus == HttpStatusCode.OK)
				{
					pullResponse.BundleSize = Math.Max(pullResponse.BundleSize, response.ResumableResponse.BundleSize);
					pullResponse.Status = PullStatus.OK;
					return pullResponse;
				}
				if (response.HttpStatus == HttpStatusCode.BadRequest && response.ResumableResponse.Status == "UNKNOWNID")
				{
					// this is not implemented currently (feb 2012 cjh)
					_progress.WriteError("The server {0} does not have the project '{1}'", _targetLabel, request.RepoId);
					return pullResponse;
				}
				if (response.HttpStatus == HttpStatusCode.BadRequest && response.ResumableResponse.Status == "RESET")
				{
					pullResponse.Status = PullStatus.Reset;
					return pullResponse;
				}
				if (response.HttpStatus == HttpStatusCode.BadRequest)
				{
					if (response.ResumableResponse.HasError)
					{
						if (response.ResumableResponse.Error == "invalid baseHash")
						{
							pullResponse.Status = PullStatus.InvalidHash;
						} else
						{
							_progress.WriteWarning("Server Error: {0}", response.ResumableResponse.Error);
						}
					}
					return pullResponse;
				}
				if (response.HttpStatus == HttpStatusCode.Unauthorized)
				{
					_progress.WriteWarning(Resources.ksHgTransptUnauthorized);
					pullResponse.Status =  PullStatus.Unauthorized;
				}
				_progress.WriteWarning("Invalid Server Response '{0}'", response.HttpStatus);
				return pullResponse;
			}
			catch (Exception e) when (e is WebException || e is HttpRequestException)
			{
				_progress.WriteWarning(String.Format("Pull data transfer failed: {0}", e.Message));
				return pullResponse;
			}
		}

		/// <summary>
		/// Progress for a pull whose data arrives as a stream rather than in chunks: the indicator and the
		/// status line are updated at most once a second, with an ETA from the rate measured so far.
		/// </summary>
		internal sealed class PullProgressReporter
		{
			private const int ReportIntervalInMilliseconds = 1000;
			private const int MinimumBytesForEta = 80000; // wait until we've transferred 80K before calculating an ETA
			private readonly IProgress _progress;
			private readonly Stopwatch _clock = Stopwatch.StartNew();
			private long _total;
			private long _firstReportBytes = -1;
			private long _firstReportMs;
			private long _lastReportMs = -ReportIntervalInMilliseconds; // so the first report goes out

			public PullProgressReporter(IProgress progress)
			{
				_progress = progress;
			}

			/// <param name="received">bytes of the bundle received so far, counting earlier requests</param>
			/// <param name="total">the bundle size, if known; the largest value seen wins, since a request
			/// that asks for the rest of the bundle only knows its own length</param>
			public void Report(long received, long total)
			{
				if (total > _total)
				{
					_total = total;
				}
				if (_total <= 0)
				{
					return;
				}
				long now = _clock.ElapsedMilliseconds;
				if (_firstReportBytes < 0)
				{
					_firstReportBytes = received;
					_firstReportMs = now;
				}
				if (received < _total && now - _lastReportMs < ReportIntervalInMilliseconds)
				{
					return;
				}
				_lastReportMs = now;
				_progress.ProgressIndicator.PercentCompleted = (int) (received * 100 / _total);
				string eta = CalculateEstimatedTimeRemaining(_total - received, BytesPerSecond(received, now));
				// a bundle's size is an int throughout the protocol
				_progress.WriteStatus(string.Format("Receiving {0} {1}", GetHumanReadableByteSize((int) _total), eta));
			}

			private double BytesPerSecond(long received, long nowMs)
			{
				long bytes = received - _firstReportBytes;
				long ms = nowMs - _firstReportMs;
				if (bytes < MinimumBytesForEta || ms < ReportIntervalInMilliseconds)
				{
					return 0; // too little to measure yet
				}
				return bytes * 1000.0 / ms;
			}
		}

		internal static string CalculateEstimatedTimeRemaining(long bytesRemaining, double bytesPerSecond)
		{
			if (bytesPerSecond <= 0)
			{
				return "";
			}
			double secondsRemaining = bytesRemaining / bytesPerSecond;
			if (secondsRemaining < 60)
			{
				return "(less than 1 minute)";
			}
			int minutesRemaining = (int) (secondsRemaining / 60);
			string minutesString = (minutesRemaining > 1) ? "minutes" : "minute";
			return String.Format("(about {0} {1})", minutesRemaining, minutesString);
		}
	}
}
