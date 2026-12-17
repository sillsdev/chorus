using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Chorus.UI.Clone;
using Chorus.VcsDrivers;
using Chorus.VcsDrivers.Mercurial;
using NUnit.Framework;
using SIL.Progress;
using SIL.TestUtilities;

namespace Chorus.Tests.UI.Clone
{
	[TestFixture]
	public class GetSharedProjectModelTests
	{
		[TestCase(DialogResult.OK, "C:\\somewhere", CloneStatus.Created)]
		[TestCase(DialogResult.Cancel, "S:\\miles", CloneStatus.Cancelled)]
		[TestCase(DialogResult.Abort, "E:\\elsewhere", CloneStatus.NotCreated)]
		[TestCase(DialogResult.None, "~/no/where", CloneStatus.NotCreated)]
		public void GetResult(DialogResult dialogResult, string cloneLocation, CloneStatus expectedStatus)
		{
			var result = GetSharedProjectModel.GetResult(dialogResult, cloneLocation);
			Assert.That(result.CloneStatus, Is.EqualTo(expectedStatus));
			Assert.That(result.ActualLocation, Is.EqualTo(expectedStatus == CloneStatus.Created ? cloneLocation : null));
		}

		[Test]
		public void HasNoExtantRepositories()
		{
			using (var hasProject = new TemporaryFolder("hasRepo"))
			{
				var newFile = Path.Combine(hasProject.Path, "test.txt");
				File.WriteAllText(newFile, "some stuff");
				Assert.AreEqual(0, GetSharedProjectModel.ExtantRepoIdentifiers(hasProject.Path, null).Count);
			}
		}

		[Test]
		public void HasExtantRepositories()
		{
			using (var parentFolder = new TemporaryFolder("parentFolder"))
			using (var childFolder = new TemporaryFolder(parentFolder, "childFolder"))
			{
				var newFile = Path.Combine(childFolder.Path, "test.txt");
				File.WriteAllText(newFile, "some stuff");
				var repo = new HgRepository(childFolder.Path, new NullProgress());
				repo.Init();
				repo.AddAndCheckinFile(newFile);

				var extantRepoIdentifiers = GetSharedProjectModel.ExtantRepoIdentifiers(parentFolder.Path, null);
				Assert.AreEqual(1, extantRepoIdentifiers.Count);
				Assert.That(extantRepoIdentifiers, Does.ContainKey(repo.Identifier));
				Assert.That(extantRepoIdentifiers[repo.Identifier], Is.EqualTo("childFolder"));
			}
		}

		[Test]
		public void ExtantRepositories_FindsRepoInOtherRepoLocation()
		{
			using (var parentFolder = new TemporaryFolder("parentFolder"))
			using (var childFolder = new TemporaryFolder(parentFolder, "childFolder"))
			using (var otherFolder = new TemporaryFolder(childFolder, "otherRepositories"))
			using (var repoFolder = new TemporaryFolder(otherFolder, "LIFT"))
			{
				var newFile = Path.Combine(repoFolder.Path, "test.txt");
				File.WriteAllText(newFile, "some stuff");
				var repo = new HgRepository(childFolder.Path, new NullProgress());
				repo.Init();
				repo.AddAndCheckinFile(newFile);

				var extantRepoIdentifiers = GetSharedProjectModel.ExtantRepoIdentifiers(parentFolder.Path, "otherRepositories");
				Assert.AreEqual(1, extantRepoIdentifiers.Count);
				Assert.That(extantRepoIdentifiers, Does.ContainKey(repo.Identifier));
				Assert.That(extantRepoIdentifiers[repo.Identifier], Is.EqualTo("childFolder"));
			}
		}

		// LT-22713: the choice dialog must list every copy of the repository, not just one.
		[Test]
		public void ExtantRepoCopies_TwoCopiesOfOneRepository_ListsBoth()
		{
			using (var parentFolder = new TemporaryFolder("parentFolder"))
			using (var firstCopy = new TemporaryFolder(parentFolder, "firstCopy"))
			using (var secondCopy = new TemporaryFolder(parentFolder, "secondCopy"))
			{
				var repo = MakeRepositoryWithHistory(firstCopy.Path);
				HgHighLevel.MakeCloneFromLocalToUsb(firstCopy.Path, secondCopy.Path, new NullProgress());

				var copies = GetSharedProjectModel.ExtantRepoCopies(parentFolder.Path, null);

				Assert.That(copies.Keys, Is.EquivalentTo(new[] { repo.Identifier }));
				Assert.That(copies[repo.Identifier], Is.EquivalentTo(new[] { firstCopy.Path, secondCopy.Path }));
				Assert.That(GetSharedProjectModel.ExtantRepoIdentifiers(parentFolder.Path, null)[repo.Identifier],
					Is.EqualTo(Path.GetFileName(copies[repo.Identifier].Last())),
					"the single-name lookup still names the last copy found");
			}
		}

		[Test]
		public void ResolveDownloadedCopy_OpenExistingCopy_DeletesTheDownloadAndReturnsTheCopy()
		{
			using (var parentFolder = new TemporaryFolder("parentFolder"))
			using (var download = new TemporaryFolder(parentFolder, "Zhire1"))
			{
				File.WriteAllText(Path.Combine(download.Path, "data.txt"), "downloaded");
				var existingCopy = Path.Combine(parentFolder.Path, "Zhire");

				var result = GetSharedProjectModel.ResolveDownloadedCopy(download.Path,
					ExistingCopyChoice.OpenExistingCopy, existingCopy);

				Assert.That(result.CloneStatus, Is.EqualTo(CloneStatus.Created));
				Assert.That(result.ExistingCopyChoice, Is.EqualTo(ExistingCopyChoice.OpenExistingCopy));
				Assert.That(result.ActualLocation, Is.EqualTo(existingCopy));
				Assert.That(download.Path, Does.Not.Exist);
			}
		}

		[TestCase(ExistingCopyChoice.MakeSeparateCopy)]
		[TestCase(ExistingCopyChoice.MakeSeparateCopyWithoutSendReceive)]
		public void ResolveDownloadedCopy_SeparateCopy_KeepsTheDownloadUnderTheUsersName(ExistingCopyChoice choice)
		{
			using (var parentFolder = new TemporaryFolder("parentFolder"))
			using (var download = new TemporaryFolder(parentFolder, "Zhire1"))
			{
				var downloadedFile = Path.Combine(download.Path, "data.txt");
				File.WriteAllText(downloadedFile, "downloaded");

				var result = GetSharedProjectModel.ResolveDownloadedCopy(download.Path, choice, null);

				Assert.That(result.CloneStatus, Is.EqualTo(CloneStatus.Created));
				Assert.That(result.ExistingCopyChoice, Is.EqualTo(choice));
				Assert.That(result.ActualLocation, Is.EqualTo(download.Path));
				Assert.That(result.ChosenExistingCopy, Is.Null);
				Assert.That(downloadedFile, Does.Exist);
				Assert.That(Directory.GetDirectories(parentFolder.Path), Is.EqualTo(new[] { download.Path }),
					"the download is not moved or copied anywhere else");
			}
		}

		// Chorus keeps both copies; the client does the replacing.
		[Test]
		public void ResolveDownloadedCopy_ReplaceExistingCopy_KeepsBothAndNamesTheCopyToReplace()
		{
			using (var parentFolder = new TemporaryFolder("parentFolder"))
			using (var existingCopy = new TemporaryFolder(parentFolder, "Zhire"))
			using (var download = new TemporaryFolder(parentFolder, "Zhire1"))
			{
				File.WriteAllText(Path.Combine(existingCopy.Path, "data.txt"), "mine");
				File.WriteAllText(Path.Combine(download.Path, "data.txt"), "downloaded");

				var result = GetSharedProjectModel.ResolveDownloadedCopy(download.Path,
					ExistingCopyChoice.ReplaceExistingCopy, existingCopy.Path);

				Assert.That(result.CloneStatus, Is.EqualTo(CloneStatus.Created));
				Assert.That(result.ExistingCopyChoice, Is.EqualTo(ExistingCopyChoice.ReplaceExistingCopy));
				Assert.That(result.ActualLocation, Is.EqualTo(download.Path));
				Assert.That(result.ChosenExistingCopy, Is.EqualTo(existingCopy.Path));
				Assert.That(Path.Combine(existingCopy.Path, "data.txt"), Does.Exist);
				Assert.That(Path.Combine(download.Path, "data.txt"), Does.Exist);
			}
		}

		[Test]
		public void ResolveDownloadedCopy_NoChoice_DeletesTheDownloadAndCancels()
		{
			using (var parentFolder = new TemporaryFolder("parentFolder"))
			using (var download = new TemporaryFolder(parentFolder, "Zhire1"))
			{
				File.WriteAllText(Path.Combine(download.Path, "data.txt"), "downloaded");

				var result = GetSharedProjectModel.ResolveDownloadedCopy(download.Path, ExistingCopyChoice.None, null);

				Assert.That(result.CloneStatus, Is.EqualTo(CloneStatus.Cancelled));
				Assert.That(result.ActualLocation, Is.Null);
				Assert.That(download.Path, Does.Not.Exist);
			}
		}

		[Test]
		public void FindExistingCopiesOfRemote_RemoteIsAlreadyHere_ReturnsEveryCopy()
		{
			using (var parentFolder = new TemporaryFolder("parentFolder"))
			using (var remote = new TemporaryFolder("remote"))
			using (var localCopy = new TemporaryFolder(parentFolder, "localCopy"))
			{
				var repo = MakeRepositoryWithHistory(remote.Path);
				HgHighLevel.MakeCloneFromLocalToUsb(remote.Path, localCopy.Path, new NullProgress());
				var model = new GetCloneFromInternetModel(parentFolder.Path)
				{
					IsCustomUrl = true,
					CustomUrl = remote.Path,
					ExistingCopies = GetSharedProjectModel.ExtantRepoCopies(parentFolder.Path, null)
				};
				Assume.That(model.ExistingCopies.Keys, Does.Contain(repo.Identifier));

				Assert.That(model.ShouldCheckForExistingCopy, Is.True);
				var found = model.FindExistingCopiesOfRemote();
				Assert.That(found.Copies, Is.EquivalentTo(new[] { localCopy.Path }));
				Assert.That(found.FromBeforeReset, Is.False);
			}
		}

		// A reset gives the server's project new history; a copy that still syncs with it is from before the reset.
		[Test]
		public void FindExistingCopiesOfRemote_ServerProjectWasReset_ReturnsTheCopiesThatSyncWithIt()
		{
			using (var parentFolder = new TemporaryFolder("parentFolder"))
			using (var oldServer = new TemporaryFolder("oldServer"))
			using (var server = new TemporaryFolder("server"))
			using (var localCopy = new TemporaryFolder(parentFolder, "localCopy"))
			using (var otherCopy = new TemporaryFolder(parentFolder, "otherCopy"))
			{
				MakeRepositoryWithHistory(oldServer.Path, "before the reset");
				HgHighLevel.MakeCloneFromLocalToUsb(oldServer.Path, localCopy.Path, new NullProgress());
				new HgRepository(localCopy.Path, new NullProgress()).SetKnownRepositoryAddresses(
					new[] { RepositoryAddress.Create("server", server.Path) });
				MakeRepositoryWithHistory(otherCopy.Path, "another project");
				var resetServer = MakeRepositoryWithHistory(server.Path, "after the reset");
				var model = new GetCloneFromInternetModel(parentFolder.Path)
				{
					IsCustomUrl = true,
					CustomUrl = server.Path,
					ExistingCopies = GetSharedProjectModel.ExtantRepoCopies(parentFolder.Path, null)
				};
				Assume.That(model.ExistingCopies.Keys, Does.Not.Contain(resetServer.Identifier));

				var found = model.FindExistingCopiesOfRemote();

				Assert.That(found.Copies, Is.EquivalentTo(new[] { localCopy.Path }), "a copy of another project is not listed");
				Assert.That(found.FromBeforeReset, Is.True);
			}
		}

		[Test]
		public void FindExistingCopiesOfRemote_NoCopyOfThisProject_ReturnsNone()
		{
			using (var parentFolder = new TemporaryFolder("parentFolder"))
			using (var server = new TemporaryFolder("server"))
			using (var otherCopy = new TemporaryFolder(parentFolder, "otherCopy"))
			{
				MakeRepositoryWithHistory(otherCopy.Path, "another project");
				MakeRepositoryWithHistory(server.Path, "this project");
				var model = new GetCloneFromInternetModel(parentFolder.Path)
				{
					IsCustomUrl = true,
					CustomUrl = server.Path,
					ExistingCopies = GetSharedProjectModel.ExtantRepoCopies(parentFolder.Path, null)
				};

				Assert.That(model.FindExistingCopiesOfRemote().Copies, Is.Empty);
			}
		}

		[TestCase(ExistingCopyChoice.OpenExistingCopy, true)]
		[TestCase(ExistingCopyChoice.ReplaceExistingCopy, true)]
		[TestCase(ExistingCopyChoice.MakeSeparateCopy, false)]
		[TestCase(ExistingCopyChoice.MakeSeparateCopyWithoutSendReceive, false)]
		public void RecordExistingCopyChoice_KeepsTheUsersNameAndStopsChecking(ExistingCopyChoice choice, bool namesTheCopy)
		{
			var model = new GetCloneFromInternetModel(Path.GetTempPath())
			{
				LocalFolderName = "Zhire2",
				ExistingCopies = new Dictionary<string, List<string>> { { "id", new List<string> { "C:\\Zhire" } } }
			};

			model.RecordExistingCopyChoice(choice, "C:\\Zhire");

			Assert.That(model.LocalFolderName, Is.EqualTo("Zhire2"));
			Assert.That(model.ChosenExistingCopy, Is.EqualTo(namesTheCopy ? "C:\\Zhire" : null));
			Assert.That(model.ShouldCheckForExistingCopy, Is.False);
		}

		// After a failed download the user can go back and ask for a different project.
		[Test]
		public void Click_FixSettingsButton_AfterAChoice_ForgetsTheChoiceAndChecksAgain()
		{
			var model = new GetCloneFromInternetModel(Path.GetTempPath())
			{
				LocalFolderName = "Zhire2",
				ExistingCopies = new Dictionary<string, List<string>> { { "id", new List<string> { "C:\\Zhire" } } }
			};
			model.RecordExistingCopyChoice(ExistingCopyChoice.ReplaceExistingCopy, "C:\\Zhire");

			model.Click_FixSettingsButton();

			Assert.That(model.ExistingCopyChoice, Is.EqualTo(ExistingCopyChoice.None));
			Assert.That(model.ChosenExistingCopy, Is.Null);
			Assert.That(model.ShouldCheckForExistingCopy, Is.True);
		}

		/// <param name="contents">Repositories made in the same second with the same contents get the same identifier.</param>
		private static HgRepository MakeRepositoryWithHistory(string folder, string contents = "some stuff")
		{
			var file = Path.Combine(folder, "test.txt");
			File.WriteAllText(file, contents);
			var repo = new HgRepository(folder, new NullProgress());
			repo.Init();
			repo.AddAndCheckinFile(file);
			return repo;
		}
	}
}
