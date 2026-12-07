using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using Chorus.Model;
using Chorus.Utilities;

namespace Chorus.VcsDrivers.Mercurial
{
	/// <summary>
	/// <see cref="HgResumeRestApiServer"/> plus a request whose response body is streamed to disk, for
	/// <see cref="HgResumeWholeBundleTransport"/>. Everything else goes through the base class untouched.
	/// </summary>
	public class HgResumeStreamingRestApiServer : HgResumeRestApiServer, IStreamingApiServer
	{
		public HgResumeStreamingRestApiServer(string url) : base(url)
		{
		}

		/// <remarks>
		/// The request is built as <see cref="HgResumeRestApiServer.Execute(string, HgResumeApiParameters, byte[], int)"/>
		/// builds a GET; keep the two in step.
		/// </remarks>
		public HgResumeApiResponse Execute(string method, HgResumeApiParameters parameters, Stream bodySink,
			Action<long, long> onBodyProgress, int secondsBeforeTimeout)
		{
			if (bodySink == null)
			{
				throw new ArgumentNullException(nameof(bodySink));
			}
			using var activity = LibChorusActivitySource.Value.StartActivity();
			activity?.SetTag("app.hgresume.method", method);
			activity?.SetTag("app.hgresume.bytes-sent", 0);
			Url = FormatUrl(_url, method, parameters);

			if (string.IsNullOrEmpty(Properties.Settings.Default.LanguageForgeUser) ||
				string.IsNullOrEmpty(ServerSettingsModel.PasswordForSession))
			{
				throw new HgResumeException("Missing username or password");
			}

			using var req = new HttpRequestMessage(HttpMethod.Get, Url);
			// Keep the exact legacy value ("HgResume v03"); the space makes it an invalid product token,
			// so add it unvalidated rather than through UserAgent.ParseAdd.
			req.Headers.TryAddWithoutValidation("User-Agent", $"HgResume v{ApiVersion}");
#if !NETFRAMEWORK
			// See the base class: lets an https server agree to HTTP/2; .NET Framework can't ask for it.
			req.Version = new Version(2, 0);
#endif
			// Send credentials pre-emptively, as the base class does.
			req.Headers.Authorization = BasicAuthHeader(
				Properties.Settings.Default.LanguageForgeUser, ServerSettingsModel.PasswordForSession);

			HgResumeApiResponse apiResponse;
			long bytesReceived;
			var stopwatch = new Stopwatch();
			stopwatch.Start();
			try
			{
				// The deadline covers the wait for the headers and is then restarted before each wait for
				// body data (see CopyBody), so it bounds a stall rather than the whole download.
				using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(secondsBeforeTimeout));
				try
				{
					using var res = _client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token)
						.GetAwaiter().GetResult();
					// .NET Framework's response stream takes no notice of the token while it waits for
					// data, so a stalled read would never return; disposing the response is what breaks
					// it (CopyBody maps the resulting exception back to a timeout). Redundant on .NET 5+.
					using var abortOnTimeout = cts.Token.Register(res.Dispose);
					if (res.StatusCode == HttpStatusCode.OK)
					{
						bytesReceived = CopyBody(res, bodySink, onBodyProgress, cts, secondsBeforeTimeout);
						apiResponse = HeadersOnlyResponse(res);
					}
					else
					{
						// HttpClient does not throw on a non-2xx status, so RESET/FAIL/etc. responses land here.
						try
						{
							apiResponse = HandleResponse(res);
						}
						catch (Exception e) when (cts.IsCancellationRequested)
						{
							// the read was broken by the timeout disposing the response
							throw new OperationCanceledException(e.Message, e, cts.Token);
						}
						bytesReceived = apiResponse.Content.Length;
					}
				}
				catch (OperationCanceledException)
				{
					// a client-side timeout is reported as null, as the base class does
					return null;
				}
			}
			finally
			{
				stopwatch.Stop();
			}
			apiResponse.ResponseTimeInMilliseconds = stopwatch.ElapsedMilliseconds;
			activity?.SetTag("app.hgresume.http-status", (int) apiResponse.HttpStatus);
			activity?.SetTag("app.hgresume.bytes-received", bytesReceived);
			return apiResponse;
		}

		/// <summary>The response for a body that has gone to the sink: the x-hgr-* headers and an empty Content.</summary>
		private static HgResumeApiResponse HeadersOnlyResponse(HttpResponseMessage res)
		{
			var headers = new WebHeaderCollection();
			foreach (var header in res.Headers)
			{
				if (header.Key.StartsWith(HgResumeApiResponseHeaders.headerPrefix, StringComparison.OrdinalIgnoreCase))
				{
					headers.Set(header.Key, string.Join(",", header.Value));
				}
			}
			return new HgResumeApiResponse
			{
				ResumableResponse = new HgResumeApiResponseHeaders(headers),
				HttpStatus = res.StatusCode,
				Content = new byte[0]
			};
		}

		// Size of the reads that move a streamed body into its sink; also how often the progress callback
		// runs and the idle timeout is re-armed.
		private const int StreamBufferSize = 81920;

		/// <summary>
		/// Copies the body of <paramref name="res"/> into <paramref name="sink"/> as it arrives, re-arming
		/// <paramref name="cts"/> before each read so that the timeout bounds the wait for data rather than
		/// the whole download. Whatever was received stays in the sink however this returns.
		/// </summary>
		/// <returns>the number of bytes copied</returns>
		/// <exception cref="OperationCanceledException">no data arrived within the timeout</exception>
		/// <exception cref="HttpRequestException">the connection was lost before the body was complete</exception>
		/// <exception cref="IOException">writing to the sink failed (e.g. the disk is full); not retryable, so
		/// it is passed on as it is rather than reported as a lost connection</exception>
		private static long CopyBody(HttpResponseMessage res, Stream sink, Action<long, long> onProgress,
			CancellationTokenSource cts, int idleTimeoutInSeconds)
		{
			long expected = res.Content.Headers.ContentLength ?? -1;
			long received = 0;
			bool reading = true; // only failures reading the response are about the connection
			try
			{
				using var body = res.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
				var buffer = new byte[StreamBufferSize];
				while (true)
				{
					cts.CancelAfter(TimeSpan.FromSeconds(idleTimeoutInSeconds));
					reading = true;
					int read = body.ReadAsync(buffer, 0, buffer.Length, cts.Token).GetAwaiter().GetResult();
					reading = false;
					if (read == 0)
					{
						break;
					}
					sink.Write(buffer, 0, read);
					received += read;
					onProgress?.Invoke(received, expected);
				}
			}
			catch (Exception e) when (reading && cts.IsCancellationRequested)
			{
				// the read was broken by the timeout disposing the response (see Execute)
				throw new OperationCanceledException(e.Message, e, cts.Token);
			}
			catch (Exception e) when (reading && (e is IOException || e is WebException || e is ObjectDisposedException))
			{
				throw new HttpRequestException(
					$"The connection was lost after {received} bytes of the response body: {e.Message}", e);
			}
			finally
			{
				sink.Flush();
			}
			if (expected >= 0 && received < expected)
			{
				throw new HttpRequestException(
					$"The connection was closed after {received} of the {expected} bytes of the response body");
			}
			return received;
		}
	}
}
