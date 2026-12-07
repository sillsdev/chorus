using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Chorus.sync;
using Chorus.Utilities;
using Chorus.VcsDrivers.Mercurial;
using LibChorus.Tests.sync;
using NUnit.Framework;
using SIL.Progress;

namespace LibChorus.Tests.VcsDrivers.Mercurial
{
	[TestFixture]
	public class HgResumeTransportTests
	{
		/// <param name="pullWholeBundle">
		/// false for <see cref="Chorus.VcsDrivers.HgTransportKind.Resumable"/> (pull in chunks), true for
		/// <see cref="Chorus.VcsDrivers.HgTransportKind.ResumableWholeBundle"/>. Tests of the download itself
		/// take it as a [Values] parameter so that they run both ways.
		/// </param>
		private static HgResumeTransportProvider GetTransportProviderForTest(TestEnvironment e, bool pullWholeBundle = false)
		{
			return new HgResumeTransportProvider(pullWholeBundle
				? new HgResumeWholeBundleTransport(e.Local.Repository, e.Label, e.ApiServer, e.MultiProgress)
				: new HgResumeTransport(e.Local.Repository, e.Label, e.ApiServer, e.MultiProgress));
		}

		[Test]
		public void Push_SingleResponse_OK()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Dummy))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.ApiServer.AddResponse(ApiResponses.Revisions(e.Local.Repository.GetTip().Number.Hash + ':' + e.Local.Repository.GetTip().Branch));
				e.LocalAddAndCommit();
				e.ApiServer.AddResponse(ApiResponses.PushComplete());
				var transport = provider.Transport;
				transport.Push();
				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));
			}
		}

		[Test]
		public void Push_SuccessfulPush_PushDataCacheDestroyed()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.LocalAddAndCommitLargeFile();
				var transport = provider.Transport;
				transport.Push();
				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));
				var dirInfo = new DirectoryInfo(Path.Combine(transport.PathToLocalStorage, "pushData"));
				Assert.That(dirInfo.GetFiles().Length, Is.EqualTo(0));
			}
		}

		[Test]
		public void Push_UnknownServerResponse_Fails()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Dummy))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.LocalAddAndCommit();
				e.ApiServer.AddResponse(ApiResponses.Custom(HttpStatusCode.SeeOther));
				e.ApiServer.AddResponse(ApiResponses.Custom(HttpStatusCode.SeeOther));
				var transport = provider.Transport;
				Assert.That(() => transport.Push(), Throws.Exception.TypeOf<HgResumeOperationFailed>());
			}
		}

		[Test]
		public void Push_SomeServerTimeOuts_Success()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Dummy))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.ApiServer.AddTimeOut();
				e.ApiServer.AddResponse(ApiResponses.Revisions(e.Local.Repository.GetTip().Number.Hash + ':' + e.Local.Repository.GetTip().Branch));
				e.LocalAddAndCommit();
				e.ApiServer.AddTimeOut();
				e.ApiServer.AddTimeOut();
				e.ApiServer.AddTimeOut();
				e.ApiServer.AddResponse(ApiResponses.PushComplete());
				var transport = provider.Transport;
				transport.Push();
				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));
			}
		}

		[Test]
		public void Push_LargeFileSizeBundle_Success()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.LocalAddAndCommitLargeFile();
				var transport = provider.Transport;
				transport.Push();
				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));
			}
		}


		[Test]
		public void Push_MultiChunkBundleAndUnBundleFails_Fail()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Dummy))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.ApiServer.AddResponse(ApiResponses.Revisions(e.Local.Repository.GetTip().Number.Hash + ':' + e.Local.Repository.GetTip().Branch));
				e.LocalAddAndCommit();
				e.ApiServer.AddResponse(ApiResponses.PushAccepted(1));
				e.ApiServer.AddResponse(ApiResponses.PushAccepted(2));
				e.ApiServer.AddResponse(ApiResponses.Reset());
				var transport = provider.Transport;
				Assert.That(() => transport.Push(), Throws.Exception.TypeOf<HgResumeOperationFailed>());
			}
		}

		[Test]
		public void Push_RemoteRevisionCacheWorksWhenReceivingMoreThanRequestedRevisions()
		{
			using (var e = new BranchingTestEnvironment("hgresumetest", ApiServerType.Dummy))
			using (var provider = GetTransportProviderForTest(e))
			{
				provider.Transport.RevisionRequestQuantity = 2;
				var first2revs = "";
				var changingFile = e.LocalAddAndCommit();
				first2revs += e.Local.Repository.GetTip().Number.Hash + ':' + e.Local.Repository.GetTip().Branch + "|";
				e.LocalChangeAndCommit(changingFile);
				first2revs += e.Local.Repository.GetTip().Number.Hash + ':' + e.Local.Repository.GetTip().Branch;
				var second2revs = "";
				e.LocalChangeAndCommit(changingFile);
				second2revs += e.Local.Repository.GetTip().Number.Hash + ':' + e.Local.Repository.GetTip().Branch + "|";
				e.LocalChangeAndCommit(changingFile);
				second2revs += e.Local.Repository.GetTip().Number.Hash + ':' + e.Local.Repository.GetTip().Branch;

				e.ApiServer.AddResponse(ApiResponses.Revisions(first2revs));
				e.ApiServer.AddResponse(ApiResponses.Revisions(second2revs));
				e.ApiServer.AddResponse(ApiResponses.Revisions(""));
				e.SetLocalAdjunct(new ProgrammableSynchronizerAdjunct("newbranch"));
				e.LocalAddAndCommit();
				e.ApiServer.AddResponse(ApiResponses.PushComplete());

				var transport = provider.Transport;

				var dbStoragePath = transport.PathToLocalStorage;
				var dbFilePath = Path.Combine(dbStoragePath, HgResumeTransport.RevisionCacheFilename);
				Assert.That(File.Exists(dbFilePath), Is.False);

				var tipHash = e.Local.Repository.GetTip().Number.Hash;
				var cacheContents = HgResumeTransport.ReadServerRevisionCache(dbFilePath);
				transport.Push();
				Assert.That(File.Exists(dbFilePath), Is.True);
				cacheContents = HgResumeTransport.ReadServerRevisionCache(dbFilePath);
				Assert.True(cacheContents.Count == 2, "should be 2 entries in the cache at this point.");
				Assert.True(cacheContents.FirstOrDefault().RemoteId == e.ApiServer.Host
						 && cacheContents.FirstOrDefault().Revision.Number.Hash == tipHash, "Cache contents incorrect");
				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));
			}
		}

		[Test]
		public void Push_RemoteRepoDbNotExistsAndSetsCorrectlyWithRevHash_Success()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Dummy))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.ApiServer.AddResponse(ApiResponses.Revisions(e.Local.Repository.GetTip().Number.Hash + ':' + e.Local.Repository.GetTip().Branch));
				e.LocalAddAndCommit();
				e.ApiServer.AddResponse(ApiResponses.PushComplete());

				var transport = provider.Transport;

				string dbStoragePath = transport.PathToLocalStorage;
				string dbFilePath = Path.Combine(dbStoragePath, HgResumeTransport.RevisionCacheFilename);
				Assert.That(File.Exists(dbFilePath), Is.False);

				var tipHash = e.Local.Repository.GetTip().Number.Hash;
				transport.Push();
				Assert.That(File.Exists(dbFilePath), Is.True);
				var cacheContents = HgResumeTransport.ReadServerRevisionCache(dbFilePath);
				Assert.True(cacheContents.Count == 1, "should only be one entry in the cache.");
				Assert.True(cacheContents.FirstOrDefault().RemoteId == e.ApiServer.Host
						 && cacheContents.FirstOrDefault().Revision.Number.Hash == tipHash, "Cache contents incorrect");
				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));
			}
		}

		[Test]
		public void Push_2PushesAndRemoteRepoDbFileUpdated_Success()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Dummy))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.ApiServer.AddResponse(ApiResponses.Revisions(e.Local.Repository.GetTip().Number.Hash + ':' + e.Local.Repository.GetTip().Branch));
				e.LocalAddAndCommit();
				e.ApiServer.AddResponse(ApiResponses.PushComplete());
				var tipHash = e.Local.Repository.GetTip().Number.Hash;
				var transport = provider.Transport;
				transport.Push();

				string dbStoragePath = transport.PathToLocalStorage;
				string dbFilePath = Path.Combine(dbStoragePath, HgResumeTransport.RevisionCacheFilename);

				var cacheContents = HgResumeTransport.ReadServerRevisionCache(dbFilePath);
				Assert.True(cacheContents.Count == 1, "should only be one entry in the cache.");
				Assert.True(cacheContents.FirstOrDefault().RemoteId == e.ApiServer.Host
						 && cacheContents.FirstOrDefault().Revision.Number.Hash == tipHash, "Cache contents incorrect");

				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));

				e.LocalAddAndCommit();
				e.LocalAddAndCommit();
				var tipHash2 = e.Local.Repository.GetTip().Number.Hash;
				e.ApiServer.AddResponse(ApiResponses.PushAccepted(1));
				e.ApiServer.AddResponse(ApiResponses.PushComplete());
				transport.Push();
				cacheContents = HgResumeTransport.ReadServerRevisionCache(dbFilePath);
				Assert.True(cacheContents.Count == 1, "should only be one entry in the cache.");
				Assert.True(cacheContents.FirstOrDefault().RemoteId == e.ApiServer.Host
						 && cacheContents.FirstOrDefault().Revision.Number.Hash == tipHash2, "Cache contents incorrect");
				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));
			}
		}

		[Test]
		public void Push_2DifferentApiServers_HgRepoFileUpdatedWithBothEntries()
		{
			using (var e1 = new TestEnvironment("api1", ApiServerType.Dummy))
			using (var provider = GetTransportProviderForTest(e1))
			{
				var api2 = new DummyApiServerForTest("api3");
				var transport2 = new HgResumeTransport(e1.Local.Repository, "api3", api2, e1.MultiProgress);

				// push to ApiServer 1
				e1.LocalAddAndCommit();
				var revisionResponse = ApiResponses.Revisions(e1.Local.Repository.GetTip().Number.Hash + ':' + e1.Local.Repository.GetTip().Branch);
				e1.ApiServer.AddResponse(revisionResponse);
				e1.LocalAddAndCommit();
				e1.ApiServer.AddResponse(ApiResponses.PushComplete());
				var tipHash1 = e1.Local.Repository.GetTip().Number.Hash;
				var transport = provider.Transport;
				transport.Push();
				e1.ApiServer.AddResponse(ApiResponses.PushComplete());  // finishPushBundle

				// push to ApiServer 2
				api2.AddResponse(revisionResponse);
				api2.AddResponse(ApiResponses.PushComplete());
				transport2.Push();

				// check contents of remoteRepoDb
				string dbStoragePath = transport.PathToLocalStorage;
				string dbFilePath = Path.Combine(dbStoragePath, HgResumeTransport.RevisionCacheFilename);
				var cacheContents = HgResumeTransport.ReadServerRevisionCache(dbFilePath);
				Assert.True(cacheContents.Count == 2, "should be two api server entries in the cache.");
				Assert.True(cacheContents.SingleOrDefault(x => x.RemoteId == e1.ApiServer.Host).Revision.Number.Hash == tipHash1, "Cache contents incorrect");
				Assert.True(cacheContents.SingleOrDefault(x => x.RemoteId == api2.Host).Revision.Number.Hash == tipHash1, "Cache contents incorrect");

				// second push
				e1.LocalAddAndCommit();
				e1.LocalAddAndCommit();
				string tipHash2 = e1.Local.Repository.GetTip().Number.Hash;
				e1.ApiServer.AddResponse(ApiResponses.PushAccepted(1));
				e1.ApiServer.AddResponse(ApiResponses.PushComplete());
				transport.Push();

				cacheContents = HgResumeTransport.ReadServerRevisionCache(dbFilePath);
				Assert.True(cacheContents.Count == 2, "should be two api server entries in the cache.");
				Assert.True(cacheContents.SingleOrDefault(x => x.RemoteId == e1.ApiServer.Host).Revision.Number.Hash == tipHash2, "Cache contents incorrect");
				Assert.True(cacheContents.SingleOrDefault(x => x.RemoteId == api2.Host).Revision.Number.Hash == tipHash1, "Cache contents incorrect");

				Assert.That(e1.Progress.AllMessages, Contains.Item("Finished sending"));
			}
		}

		[Test]
		public void Pull_UnknownServerResponse_Fails()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Dummy))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.ApiServer.AddResponse(ApiResponses.Custom(HttpStatusCode.ServiceUnavailable));
				var transport = provider.Transport;
				Assert.That(() => transport.Pull(), Throws.Exception.TypeOf<HgResumeOperationFailed>());
			}
		}

		[Test]
		public void Pull_NoChangesInRepo_NoChanges([Values] bool pullWholeBundle)
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				Assert.That(e.Local.Repository.GetTip().Number.Hash, Is.EqualTo(e.Remote.Repository.GetTip().Number.Hash));
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("No changes"));
			}
		}

		[Test]
		public void Pull_BundleInOneChunk_Success([Values] bool pullWholeBundle)
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommit();
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
			}
		}

		[Test]
		public void Pull_SucessfulPull_PullBundleDataIsRemoved()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommit();
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
				var dirInfo = new DirectoryInfo(Path.Combine(transport.PathToLocalStorage, "pullData"));
				Assert.That(dirInfo.GetFiles().Length, Is.EqualTo(0));
			}
		}


		[Test]
		public void Pull_BundleInMultipleChunks_Success()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommitLargeFile();
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
				var chunkSizes = e.ApiServer.PullChunkSizesRequested;
				Assert.That(chunkSizes, Has.Count.GreaterThan(1), "a >1MB bundle should take more than one chunk");
				Assert.That(chunkSizes[0], Is.EqualTo(5000), "the first chunk should be the small initial size");
				Assert.That(chunkSizes[1], Is.GreaterThan(chunkSizes[0]), "the chunk size should grow after a quick first chunk");
			}
		}

		/// <summary>
		/// A one byte probe brings back the bundle size; then all but the last byte of that is asked for
		/// at once (the server can serve it even while still making the bundle), then the rest.
		/// </summary>
		[Test]
		public void Pull_LargeBundle_ProbeThenAllTheServerHasThenTheRest()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle: true))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommitLargeFile();
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
				var offsets = e.ApiServer.PullOffsetsRequested;
				Assert.That(offsets, Has.Count.EqualTo(3));
				Assert.That(offsets[0], Is.EqualTo(0));
				Assert.That(offsets[1], Is.EqualTo(1));
				Assert.That(offsets[2], Is.GreaterThan(1024 * 1024), "the second request should have fetched all but one byte of a >1MB bundle");
			}
		}

		/// <summary>
		/// An "in progress" reply doesn't say how far the server has got, so the next request is a probe
		/// (served as soon as the bundle has grown) rather than another request for the rest (which would
		/// wait out the server's whole poll).
		/// </summary>
		[Test]
		public void Pull_InProgressWhenCaughtUp_ProbesNext()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle: true))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommitLargeFile();
				// call 1 is getRevisions, 2 the probe, 3 the bulk of the bundle, 4 the request for the rest
				e.ApiServer.AddInProgressResponse(4);
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
				var offsets = e.ApiServer.PullOffsetsRequested;
				var chunkSizes = e.ApiServer.PullChunkSizesRequested;
				Assert.That(chunkSizes, Has.Count.EqualTo(4));
				Assert.That(chunkSizes[2], Is.EqualTo(int.MaxValue - offsets[2]), "the third request should ask for the rest");
				Assert.That(chunkSizes[3], Is.EqualTo(1), "after \"in progress\" the next request should be a probe");
				Assert.That(offsets[3], Is.EqualTo(offsets[2]));
			}
		}

		/// <summary>
		/// One request can carry the whole bundle, so a cancel has to stop it part-way rather than wait for
		/// it to finish; the bytes that did arrive are kept and the next pull resumes after them.
		/// </summary>
		[Test]
		public void Pull_UserCancelsMidBody_StopsAndNextPullResumesFromBytesReceived()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle: true))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommitLargeFile();
				// call 1 is getRevisions, call 2 the one byte probe, call 3 the request for the bulk of the bundle
				e.ApiServer.AddCancelMidBody(3);
				var transport = provider.Transport;
				Assert.That(() => transport.Pull(), Throws.Exception.TypeOf<UserCancelledException>());
				e.Progress.CancelRequested = false;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
				var offsets = e.ApiServer.PullOffsetsRequested;
				var bulk = e.ApiServer.PullChunkSizesRequested[1];
				Assert.That(offsets[2], Is.EqualTo(1 + bulk / 2), "the next pull should resume where the cancelled body stopped");
			}
		}

		[TestCase(0, 0, 1, TestName = "ChunkSizeToAskFor_NothingKnown_OneByteProbe")]
		[TestCase(500, 0, 1, TestName = "ChunkSizeToAskFor_NothingKnownButDataOnDisk_OneByteProbe")]
		[TestCase(0, 1000, 999, TestName = "ChunkSizeToAskFor_ServerHasMore_AllButTheLastByte")]
		[TestCase(400, 1000, 599, TestName = "ChunkSizeToAskFor_ServerHasMoreThanOffset_AllButTheLastByte")]
		[TestCase(999, 1000, int.MaxValue - 999, TestName = "ChunkSizeToAskFor_CaughtUp_TheRest")]
		[TestCase(1000, 1000, int.MaxValue - 1000, TestName = "ChunkSizeToAskFor_HaveItAll_TheRest")]
		public void ChunkSizeToAskFor_ExpectedSize(int offset, int lastReportedBundleSize, int expected)
		{
			Assert.That(HgResumeWholeBundleTransport.ChunkSizeToAskFor(offset, lastReportedBundleSize), Is.EqualTo(expected));
		}

		[Test]
		public void Pull_ConnectionLostMidBundle_ResumesFromBytesReceived()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle: true))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommitLargeFile();
				const int bytesBeforeInterruption = 100000;
				// call 1 is getRevisions, call 2 the one byte probe, call 3 the request for the bulk of the bundle
				e.ApiServer.AddInterruptedResponse(3, bytesBeforeInterruption);
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
				var offsets = e.ApiServer.PullOffsetsRequested;
				Assert.That(offsets.Take(3), Is.EqualTo(new[] { 0, 1, 1 + bytesBeforeInterruption }),
					"the request after the cut should resume at the end of the bytes that arrived");
				Assert.That(offsets, Is.Ordered.Ascending);
			}
		}

		[Test]
		public void Pull_SomeTimeOuts_Success([Values] bool pullWholeBundle)
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommitLargeFile();
				e.ApiServer.AddTimeoutResponse(2);
				e.ApiServer.AddTimeoutResponse(3);
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
			}
		}

		[Test]
		public void Pull_PullOperationFailsMidway_ContinuesToCompletion([Values] bool pullWholeBundle)
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommitLargeFile();
				e.ApiServer.AddFailResponse(3);
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
			}
		}

		[Test]
		public void Push_UserCancelsMidwayAndBeginsAgainWithAdditionalPush_Resumes()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.LocalAddAndCommitLargeFile();
				e.ApiServer.AddCancelResponse(3);
				var transport = provider.Transport;
				Assert.That(() => transport.Push(), Throws.Exception.TypeOf<UserCancelledException>());
				e.Progress.CancelRequested = false;
				e.ApiServer.AddCancelResponse(6);
				Assert.That(() => transport.Push(), Throws.Exception.TypeOf<UserCancelledException>());
				e.Progress.CancelRequested = false;
				transport.Push();
				Assert.That(e.Progress.AllMessages, Contains.Item("Resuming push operation at 175KB sent"));
				Assert.That(e.Progress.AllMessages, Contains.Item("Resuming push operation at 346KB sent"));
				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));
			}
		}

		[Test]
		public void Push_UserCancelsMidwayThenRepoChanges_PushDoesNotResume()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.LocalAddAndCommitLargeFile();
				e.ApiServer.AddCancelResponse(2);
				var transport = provider.Transport;
				Assert.That(() => transport.Push(), Throws.Exception.TypeOf<UserCancelledException>());
				e.Progress.CancelRequested = false;
				e.RemoteAddAndCommit();
				transport.Push();
				Assert.That(e.Progress.AllMessagesString().Contains("Resuming push operation at"), Is.Not.True);
				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));
			}
		}

		[Test]
		public void Pull_UserCancelsMidwayTheRemoteRepoChanges_PullFinishesSecondPull([Values] bool pullWholeBundle)
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommitLargeFile();
				e.ApiServer.AddCancelResponse(2);
				var transport = provider.Transport;
				Assert.That(() => transport.Pull(), Throws.Exception.TypeOf<UserCancelledException>());
				e.Progress.CancelRequested = false;
				e.RemoteAddAndCommit();
				transport.Pull();
				IEnumerable<string> msgs = e.Progress.Messages.Where(x => x == "Pull operation completed successfully");
				Assert.That(msgs.ToList(), Has.Count.EqualTo(1));
			}
		}

		[Test]
		public void Push_ServerNotAvailableMidTransaction_NotAvailableMessage()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.LocalAddAndCommitLargeFile();
				var serverMessage = "The server is down for scheduled maintenance";
				e.ApiServer.AddServerUnavailableResponse(2, serverMessage);
				var transport = provider.Transport;
				transport.Push();
				Assert.That(e.Progress.AllMessages, Contains.Item("Server temporarily unavailable: " + serverMessage));
				Assert.That(e.Progress.AllMessages, Has.No.Member("Finished sending"));
			}
		}

		[Test]
		public void Pull_ServerNotAvailableMidTransaction_NotAvailableMessage([Values] bool pullWholeBundle)
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommitLargeFile();
				var serverMessage = "The server is down for scheduled maintenance";
				e.ApiServer.AddServerUnavailableResponse(2, serverMessage);
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Server temporarily unavailable: " + serverMessage));
				Assert.That(e.Progress.AllMessages, Has.No.Member("Pull operation completed successfully"));
			}
		}

		[Test]
		public void Pull_InitialServerResponseServerNotAvailable_NotAvailableMessage()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Dummy))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				var serverMessage = "The server is down for scheduled maintenance";
				var revisionResponse = ApiResponses.Custom(HttpStatusCode.OK);
				revisionResponse.Content = Encoding.UTF8.GetBytes((e.Local.Repository.GetTip().Number.Hash + ":").ToArray());
				e.ApiServer.AddResponse(revisionResponse);
				e.ApiServer.AddResponse(ApiResponses.NotAvailable(serverMessage));
				e.ApiServer.AddResponse(ApiResponses.PullNoChange());
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Server temporarily unavailable: " + serverMessage));
				Assert.That(e.Progress.AllMessages, Has.No.Member("The pull operation completed successfully"));
			}
		}

		[Test]
		public void Pull_GetRevisionServerResponseServerNotAvailable_NotAvailableMessageAndFails()
		{
			using(var e = new TestEnvironment("hgresumetest", ApiServerType.Dummy))
			using(var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				var serverMessage = "The server is down for scheduled maintenance";
				e.ApiServer.AddResponse(ApiResponses.NotAvailable(serverMessage));
				e.ApiServer.AddResponse(ApiResponses.NotAvailable(serverMessage));
				var revisionResponse = ApiResponses.Custom(HttpStatusCode.OK);
				revisionResponse.Content = Encoding.UTF8.GetBytes((e.Local.Repository.GetTip().Number.Hash + ":").ToArray());
				e.ApiServer.AddResponse(revisionResponse);
				e.ApiServer.AddResponse(ApiResponses.PullNoChange());
				var transport = provider.Transport;
				Assert.Throws(typeof(HgResumeOperationFailed), () => transport.Pull());
				Assert.That(e.Progress.AllMessages, Contains.Item("Server temporarily unavailable: " + serverMessage));
				Assert.That(e.Progress.AllMessages, Has.No.Member("No changes"));
			}
		}

		[Test]
		public void Push_InitialServerResponseServerNotAvailable_NotAvailableMessage()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Dummy))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				var serverMessage = "The server is down for scheduled maintenance";
				var revisionResponse = ApiResponses.Custom(HttpStatusCode.OK);
				revisionResponse.Content = Encoding.UTF8.GetBytes("0:default").ToArray();
				e.ApiServer.AddResponse(revisionResponse);
				e.ApiServer.AddResponse(ApiResponses.NotAvailable(serverMessage));
				e.ApiServer.AddResponse(ApiResponses.PushComplete());
				var transport = provider.Transport;
				transport.Push();
				Assert.That(e.Progress.AllMessages, Contains.Item("Server temporarily unavailable: " + serverMessage));
				Assert.That(e.Progress.AllMessages, Has.No.Member("The pull operation completed successfully"));
			}
		}

		[Test]
		public void Pull_LocalRepoAndRemoteRepoUpdatedIndependently_Success()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.LocalAddAndCommit();
				e.RemoteAddAndCommit();
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
			}
		}

		[Test]
		public void Clone_LocalRepoEmpty_ReposAreIdentical([Values] bool pullWholeBundle)
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle))
			{
				e.RemoteAddAndCommit();
				e.RemoteAddAndCommit();
				e.RemoteAddAndCommit();
				var transport = provider.Transport;
				transport.Clone();
				Assert.That(e.Local.Repository.GetTip().Number.Hash, Is.EqualTo(e.Remote.Repository.GetTip().Number.Hash));
			}
		}

		[Test]
		public void Pull_InvalidBaseHashFromServer_ClientRecoversSuccessfully([Values] bool pullWholeBundle)
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e, pullWholeBundle))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.RemoteAddAndCommit();
				var transport = provider.Transport;
				transport.Pull();
				// at this point the local server has cached the tip of the repo
				e.Remote.Repository.RollbackWorkingDirectoryToLastCheckin();
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Has.No.Member("Pull operation failed"));
			}
		}

		[Test]
		public void Push_InvalidBaseHashFromServer_ClientRecoversSuccessfully()
		{
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.LocalAddAndCommit();
				var transport = provider.Transport;
				transport.Push();
				// at this point the transport has cached the tip of the remote repo
				e.Remote.Repository.RollbackWorkingDirectoryToLastCheckin();
				e.LocalAddAndCommit();
				Assert.That(() => transport.Push(), Throws.Nothing);
			}
		}

		[Test]
		public void Push_RemoteRepoIsEmptyRepo_PushesBundleSuccessfully()
		{
			// TODO: this test succeeds but for the wrong reason.
			// Make sure that a inited repo can have a bundle applied to it; currently there are "transaction abort" and "rollback completed" messages
			using (var e = new TestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.LocalAddAndCommit();
				var transport = provider.Transport;
				transport.Push();
				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));
			}
		}

		[Test]
		public void Push_RemoteOnNewBranch_DoesNotThrow()
		{
			using (var e = new BranchingTestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.SetRemoteAdjunct(new BranchTestAdjunct() { BranchName = "newRemoteBranch"});
				e.RemoteAddAndCommit();
				var transport = provider.Transport;
				Assert.That(() => transport.Push(), Throws.Nothing);
			}
		}

		[Test]
		public void Push_RemoteOnNewBranch_SendsData()
		{
			using (var e = new BranchingTestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.SetRemoteAdjunct(new BranchTestAdjunct() { BranchName = "newRemoteBranch" });
				e.RemoteAddAndCommit();
				e.LocalAddAndCommit();
				var transport = provider.Transport;
				Assert.That(() => transport.Push(), Throws.Nothing);
				Assert.That(e.Progress.AllMessages, !Contains.Item("No changes to send.  Push operation completed"));
			}
		}

		[Test]
		public void Push_LocalOnNewBranch_DoesNotThrow()
		{
			using (var e = new BranchingTestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.SetLocalAdjunct(new BranchTestAdjunct() { BranchName = "newLocalBranch" });
				e.LocalAddAndCommit();
				var transport = provider.Transport;
				Assert.That(() => transport.Push(), Throws.Nothing);
			}
		}

		[Test]
		public void Push_LocalOnNewBranch_SendsData()
		{
			using (var e = new BranchingTestEnvironment("localonnewbranch", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.SetLocalAdjunct(new BranchTestAdjunct() { BranchName = "newLocalBranch" });
				e.RemoteAddAndCommit();
				e.LocalAddAndCommit();
				var transport = provider.Transport;
				Assert.That(() => transport.Push(), Throws.Nothing);
				Assert.That(e.Progress.AllMessages, !Contains.Item("No changes to send.  Push operation completed"));
			}
		}

		[Test]
		public void Push_LocalOnNewBranchRevisionsExceedQuantity_SendsData()
		{
			using (var e = new BranchingTestEnvironment("localonnewbranch", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.SetLocalAdjunct(new BranchTestAdjunct() { BranchName = "newLocalBranch" });
				e.RemoteAddAndCommit();
				e.LocalAddAndCommit();
				var transport = provider.Transport;
				Assert.That(() => transport.Push(), Throws.Nothing);
				Assert.That(e.Progress.AllMessages, !Contains.Item("No changes to send.  Push operation completed"));
			}
		}

		[Test]
		public void Pull_LocalOnNewBranch_Success()
		{
			using (var e = new BranchingTestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.SetLocalAdjunct(new BranchTestAdjunct { BranchName = "localBranch"});
				e.LocalAddAndCommit();
				e.RemoteAddAndCommit();
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
			}
		}

		[Test]
		public void Pull_RemoteOnNewBranch_Success()
		{
			using (var e = new BranchingTestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.SetRemoteAdjunct(new BranchTestAdjunct { BranchName = "remoteBranch" });
				e.LocalAddAndCommit();
				e.RemoteAddAndCommit();
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("Pull operation completed successfully"));
			}
		}

		[Test]
		public void Pull_OneLocalChangeNothingToPullOn2BranchRemote_Success()
		{
			using (var e = new BranchingTestEnvironment("hgresumetest", ApiServerType.Pull))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.SetLocalAdjunct(new BranchTestAdjunct { BranchName = "branch2" });
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.LocalAddAndCommit();
				var transport = provider.Transport;
				transport.Pull();
				Assert.That(e.Progress.AllMessages, Contains.Item("No changes"));
			}
		}

		[Test]
		public void Push_OneLocalChangeNothingToPullOn2BranchRemote_Success()
		{
			using (var e = new BranchingTestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e))
			{
				e.LocalAddAndCommit();
				e.SetLocalAdjunct(new BranchTestAdjunct { BranchName = "branch2" });
				e.LocalAddAndCommit();
				e.CloneRemoteFromLocal();
				e.LocalAddAndCommit();
				var transport = provider.Transport;
				transport.Push();
				Assert.That(e.Progress.AllMessages, Contains.Item("Finished sending"));
			}
		}

		[Test]
		public void Push_RemoteRepoIsUnrelated_Throws()
		{
			using (var e1 = new TestEnvironment("hgresumetest", ApiServerType.Push))
			using (var provider = GetTransportProviderForTest(e1))
			{
				e1.LocalAddAndCommit();
				e1.RemoteAddAndCommit();
				var transport = provider.Transport;
				Assert.That(() => transport.Push(), Throws.TypeOf<HgResumeOperationFailed>());
			}
		}

        // regression test for bug http://jira.palaso.org/issues/browse/CHR-30
	    [Test]
	    public void CalculateEstimatedTimeRemaining_VeryLargeBundleSize_DoesNotThrow()
	    {
	        const int largeBundleSize = 2147000000; // 2 GB
	        const int chunkSize = 5000;
	        const int startOfWindow = 100000;
            Assert.DoesNotThrow(() => HgResumeTransport.CalculateEstimatedTimeRemaining(largeBundleSize, chunkSize, startOfWindow));
	    }

        [Test]
        public void CalculateEstimatedTimeRemaining_ExpectedTimeRemainingString()
        {
            const int bundleSize = 5000000;
            const int chunkSize = 100000;
            const int startOfWindow = 100000;
            Assert.That(HgResumeTransport.CalculateEstimatedTimeRemaining(bundleSize, chunkSize, startOfWindow), Is.EqualTo("(about 5 minutes)"));
        }

		[Test]
		public void RoundTripLastKnownCommonBases_ResultsAreTheSame()
		{
			string storagePath = Path.Combine(Path.GetTempPath(), "HgResumeTransportTest");
			var expectedRevisions = new List<Revision>()
			{
				new Revision()
				{
					Branch = "test1",
					Number = new RevisionNumber()
					{
						Hash = "hash1",
						LocalRevisionNumber = "abc",
						LongHash = "long hash"
					},
					Summary = "summary",
					UserId = "123",
					Tag = "hello",
					DateString = "a date?",
					Parents =
					{
						new RevisionNumber()
						{
							LocalRevisionNumber = "parent1",
							Hash = "parent hash",
							LongHash = "parent long hash"
						}
					}
				},
				new Revision()
				{
					Branch = "test2",
					Number = new RevisionNumber()
					{
						Hash = "hash2",
						LocalRevisionNumber = "def",
						LongHash = "long hash 2"
					},
					Summary = "summary 2",
					UserId = "456",
					Tag = "hello 2",
					DateString = "a date 2?",
					Parents =
					{
						new RevisionNumber()
						{
							LocalRevisionNumber = "parent2",
							Hash = "parent hash 2",
							LongHash = "parent long hash 2"
						}
					}
				}
			};

			HgResumeTransport.SetLastKnownCommonBases(expectedRevisions, storagePath, "id1");
			var actualRevisions = HgResumeTransport.GetLastKnownCommonBases(storagePath, "id1");
			Assert.That(actualRevisions.Count, Is.EqualTo(expectedRevisions.Count));
			for (int i = 0; i < expectedRevisions.Count; i++)
			{
				var actualRevision = actualRevisions[i];
				var expectedRevision = expectedRevisions[i];
				Assert.That(actualRevision.Branch, Is.EqualTo(expectedRevision.Branch));
				Assert.That(actualRevision.Number.Hash, Is.EqualTo(expectedRevision.Number.Hash));
				Assert.That(actualRevision.Number.LocalRevisionNumber, Is.EqualTo(expectedRevision.Number.LocalRevisionNumber));
				Assert.That(actualRevision.Number.LongHash, Is.EqualTo(expectedRevision.Number.LongHash));
				Assert.That(actualRevision.Summary, Is.EqualTo(expectedRevision.Summary));
				Assert.That(actualRevision.UserId, Is.EqualTo(expectedRevision.UserId));
				Assert.That(actualRevision.Tag, Is.EqualTo(expectedRevision.Tag));
				Assert.That(actualRevision.DateString, Is.EqualTo(expectedRevision.DateString));
				Assert.That(actualRevision.Parents.Count, Is.EqualTo(expectedRevision.Parents.Count));
				for (int j = 0; j < expectedRevision.Parents.Count; j++)
				{
					var actualRevisionParent = actualRevision.Parents[j];
					var expectedRevisionParent = expectedRevision.Parents[j];
					Assert.That(actualRevisionParent.LocalRevisionNumber, Is.EqualTo(expectedRevisionParent.LocalRevisionNumber));
					Assert.That(actualRevisionParent.Hash, Is.EqualTo(expectedRevisionParent.Hash));
					Assert.That(actualRevisionParent.LongHash, Is.EqualTo(expectedRevisionParent.LongHash));
				}
			}
		}

		[Test]
		public void PullProgressReporter_FirstPartialReport_WritesStatus()
		{
			var progress = new ProgressForTest { ProgressIndicator = new NullProgressIndicator() };
			var reporter = new HgResumeWholeBundleTransport.PullProgressReporter(progress);
			reporter.Report(100000, 1000000);
			Assert.That(progress.Statuses, Has.Some.StartsWith("Receiving"),
				"progress should show before the whole bundle has arrived");
		}

		[TestCase(0, 1000.0, "(less than 1 minute)")]
		[TestCase(1000, 0.0, "")]
		[TestCase(59000, 1000.0, "(less than 1 minute)")]
		[TestCase(60000, 1000.0, "(about 1 minute)")]
		[TestCase(300000, 1000.0, "(about 5 minutes)")]
		public void CalculateEstimatedTimeRemaining_FromRate_ExpectedString(long bytesRemaining, double bytesPerSecond, string expected)
		{
			Assert.That(HgResumeWholeBundleTransport.CalculateEstimatedTimeRemaining(bytesRemaining, bytesPerSecond), Is.EqualTo(expected));
		}

		private class BranchTestAdjunct : ISychronizerAdjunct
		{
			public bool WasUpdated { get; private set; }
			public string BranchName { get; set; }
			public void PrepareForInitialCommit(IProgress progress)
			{}

			public void SimpleUpdate(IProgress progress, bool isRollback)
			{
				WasUpdated = true;
			}

			public void PrepareForPostMergeCommit(IProgress progress)
			{
				WasUpdated = true;
			}

			public void CheckRepositoryBranches(IEnumerable<Revision> branches, IProgress progress)
			{}
		}
	}
}
