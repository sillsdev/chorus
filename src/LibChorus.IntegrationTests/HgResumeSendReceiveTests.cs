using System;
using System.IO;
using System.Linq;
using Chorus.Model;
using Chorus.VcsDrivers;
using Chorus.VcsDrivers.Mercurial;
using NUnit.Framework;
using SIL.Progress;
using SIL.TestUtilities;

namespace LibChorus.IntegrationTests
{
	/// <summary>
	/// Send/receive through the real resumable transport against the hgresume container, once pulling in
	/// chunks and once pulling the whole bundle.
	/// </summary>
	[TestFixture(HgTransportKind.Resumable)]
	[TestFixture(HgTransportKind.ResumableWholeBundle)]
	public class HgResumeSendReceiveTests
	{
		private readonly HgTransportKind _transport;
		private TemporaryFolder _folder;
		private StringBuilderProgress _progress;

		public HgResumeSendReceiveTests(HgTransportKind transport)
		{
			_transport = transport;
		}

		[SetUp]
		public void SetUp()
		{
			_folder = new TemporaryFolder("HgResumeSendReceiveTests");
			// the transport reports progress through ProgressIndicator, which is null by default
			_progress = new StringBuilderProgress { ShowVerbose = true, ProgressIndicator = new NullProgressIndicator() };
			new ServerSettingsModel { Username = "test", Password = "test", RememberPassword = false }.SaveUserSettings();
		}

		[TearDown]
		public void TearDown()
		{
			if (TestContext.CurrentContext.Result.Outcome.Status == NUnit.Framework.Interfaces.TestStatus.Failed)
				TestContext.WriteLine("--- Chorus progress ---\n" + _progress.Text);
			_folder.Dispose();
		}

		[Test]
		public void Push_NewRepo_ServerHasEveryRevision()
		{
			var url = HgResumeServer.CreateRepo(out var code);
			var local = CreateLocalRepo("local", commits: 3);

			local.Push(Address(url), url);

			Assert.That(HgResumeServer.GetRevisions(code), Is.EquivalentTo(LocalRevisions(local)));
		}

		[Test]
		public void Push_BundleLargerThanOneChunk_ServerHasEveryRevision()
		{
			var url = HgResumeServer.CreateRepo(out var code);
			var local = CreateLocalRepo("local", commits: 1);
			// random bytes don't compress, so the bundle stays bigger than the transport's first chunks
			var bytes = new byte[3 * 1024 * 1024];
			new Random(1).NextBytes(bytes);
			var bigFile = Path.Combine(local.PathToRepo, "big.bin");
			File.WriteAllBytes(bigFile, bytes);
			local.AddAndCheckinFile(bigFile);

			local.Push(Address(url), url);

			Assert.That(HgResumeServer.GetRevisions(code), Is.EquivalentTo(LocalRevisions(local)));
		}

		[Test]
		public void Clone_AfterPush_HasSameRevisionsAndFiles()
		{
			var url = HgResumeServer.CreateRepo(out _);
			var local = CreateLocalRepo("local", commits: 2);
			local.Push(Address(url), url);

			var clonePath = HgRepository.Clone(Address(url), Path.Combine(_folder.Path, "clone"), _progress);
			var clone = new HgRepository(clonePath, _progress);

			Assert.That(LocalRevisions(clone), Is.EquivalentTo(LocalRevisions(local)));
			Assert.That(File.ReadAllText(Path.Combine(clonePath, "file1.txt")), Is.EqualTo("contents 1"));
		}

		[Test]
		public void Clone_LargeBundle_HasSameRevisions()
		{
			var url = HgResumeServer.CreateRepo(out var code);
			var local = CreateLocalRepo("local", commits: 1);
			AddRandomFile(local, "big.bin", 3 * 1024 * 1024);
			local.Push(Address(url), url);

			var clonePath = HgRepository.Clone(Address(url), Path.Combine(_folder.Path, "clone"), _progress);

			Assert.That(LocalRevisions(new HgRepository(clonePath, _progress)), Is.EquivalentTo(HgResumeServer.GetRevisions(code)));
			Assert.That(File.ReadAllBytes(Path.Combine(clonePath, "big.bin")), Is.EqualTo(File.ReadAllBytes(Path.Combine(local.PathToRepo, "big.bin"))));
		}

		/// <summary>
		/// The connection is cut part-way through the download several times over. Pulling the whole bundle,
		/// it comes down in one request, and each time the pull has to carry on from the bytes that arrived
		/// rather than start again; pulling in chunks, the chunk that was cut off is asked for again.
		/// </summary>
		[Test]
		public void Clone_ConnectionCutRepeatedly_ResumesFromBytesReceived()
		{
			var url = HgResumeServer.CreateRepo(out var code);
			var local = CreateLocalRepo("local", commits: 1);
			AddRandomFile(local, "big.bin", 3 * 1024 * 1024);
			local.Push(Address(url), url);

			const int bytesPerConnection = 400 * 1024;
			using (var proxy = new ConnectionCuttingProxy(new Uri(url), bytesPerConnection, cuts: 4))
			{
				var flakyUrl = proxy.BaseUrl + code;
				var clonePath = HgRepository.Clone(Address(flakyUrl), Path.Combine(_folder.Path, "clone"), _progress);

				Assert.That(proxy.Cuts, Is.EqualTo(4), "the proxy should have cut the download four times");
				Assert.That(_progress.Text, Does.Contain(_transport == HgTransportKind.ResumableWholeBundle
					? "Pull failed after receiving"
					: "Pull data chunk failed"));
				Assert.That(LocalRevisions(new HgRepository(clonePath, _progress)), Is.EquivalentTo(HgResumeServer.GetRevisions(code)));
				Assert.That(File.ReadAllBytes(Path.Combine(clonePath, "big.bin")), Is.EqualTo(File.ReadAllBytes(Path.Combine(local.PathToRepo, "big.bin"))));
			}
		}

		[Test]
		public void Pull_ServerHasNewChange_LocalGetsIt()
		{
			var url = HgResumeServer.CreateRepo(out var code);
			var local = CreateLocalRepo("local", commits: 1);
			local.Push(Address(url), url);
			HgResumeServer.CommitOnServer(code, "fromServer.txt", "server contents");

			Assert.That(local.Pull(Address(url), url), Is.True, "Pull should report that it received changes");

			Assert.That(LocalRevisions(local), Is.EquivalentTo(HgResumeServer.GetRevisions(code)));
		}

		[Test]
		public void Pull_NothingNew_ReturnsFalse()
		{
			var url = HgResumeServer.CreateRepo(out _);
			var local = CreateLocalRepo("local", commits: 1);
			local.Push(Address(url), url);

			Assert.That(local.Pull(Address(url), url), Is.False);
		}

		private HgRepository CreateLocalRepo(string name, int commits)
		{
			var path = Path.Combine(_folder.Path, name);
			Directory.CreateDirectory(path);
			var repo = HgRepository.CreateRepositoryInExistingDir(path, _progress);
			for (var i = 1; i <= commits; i++)
			{
				var file = Path.Combine(path, $"file{i}.txt");
				File.WriteAllText(file, $"contents {i}");
				repo.AddAndCheckinFile(file);
			}
			return repo;
		}

		private RepositoryAddress Address(string url) => new HttpRepositoryPath("hgresume", url, false, _transport);

		/// <summary>random bytes don't compress, so the bundle stays about as big as the file</summary>
		private static void AddRandomFile(HgRepository repo, string name, int size)
		{
			var bytes = new byte[size];
			new Random(1).NextBytes(bytes);
			var path = Path.Combine(repo.PathToRepo, name);
			File.WriteAllBytes(path, bytes);
			repo.AddAndCheckinFile(path);
		}

		private static string[] LocalRevisions(HgRepository repo) =>
			repo.GetAllRevisions().Select(r => r.Number.Hash).ToArray();
	}
}
