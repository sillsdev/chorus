using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Chorus.VcsDrivers.Mercurial;
using L10NSharp;
using SIL.Code;
using SIL.Progress;
using SIL.Reporting;

namespace Chorus.UI.Clone
{
	/// <summary>
	/// A model that lets a user select a source repository to clone locally.
	/// </summary>
	public class GetSharedProjectModel
	{
		public ExtantRepoSource RepositorySource { get; set; }

		/// <summary>
		/// When true, getting a project that is already on this computer offers to open the copy
		/// already here or to get a separate copy, with or without Send/Receive, instead of
		/// deleting the download after a warning (the default, when false). From the Internet this
		/// is asked before the download where the server allows; otherwise, as for a Chorus Hub
		/// download, once the download has arrived. <see cref="CloneResult.ExistingCopyChoice"/>
		/// reports the answer, and the client must act on it as each
		/// <see cref="ExistingCopyChoice"/> value describes.
		/// </summary>
		public bool OfferExistingCopyChoice { get; set; }

		/// <summary>
		/// When set, with <see cref="OfferExistingCopyChoice"/>, the choice also offers to replace
		/// a copy with a fresh download (<see cref="ExistingCopyChoice.ReplaceExistingCopy"/>).
		/// Called with each copy's repository folder; returns null when that copy can be replaced,
		/// or a short sentence telling the user why not, shown in place of the option's
		/// description. When null, replacing is not offered.
		/// </summary>
		public Func<string, string> ReasonCopyCannotBeReplaced { get; set; }

		/// <summary>
		/// Get a teammate's shared project from the specified source.
		/// </summary>
		/// <param name="parent">Window that will be parent of progress window</param>
		/// <param name="projectFilter">Function taking a directory path and telling whether it contains the right sort of repo</param>
		/// <param name="hubQuery">String on which to build a URL query to ChorusHub to accomplish the purpose of 'projectFilter'
		/// in the ChorusHub environment</param>
		/// <example>FLExBridge sends "fileExtension=.lift|._custom_properties" to get both LIFT and FLExBridge repos, but not Bloom ones,
		/// for instance. The server looks in the project's .hg/store/data folder for a file ending in .lift.i or ._custom_properties.i</example>
		/// <param name="baseProjectDirForNewClone">The base folder for the new clone, if created.</param>
		/// <param name="baseProjectDirInWhichToSearchForRepositories">The directory which contains projects we already have, and where the result should go</param>
		/// <param name="lowerLevelRepoPath">Optionally specifies another place to look for existing repos: look in this subfolder of each folder in baseProjectDirInWhichToSearchForRepositories.
		/// This is used in FLEx (passing "OtherRepositories") so existing LIFT repos linked to FW projects can be found. Pass null if not used.</param>
		/// <param name="preferredClonedFolderName"></param>
		/// <param name="howToSendReceiveMessageText">This string is appended to the message we build when we have received a repo and can't keep it, because
		/// it has the same hash as an existing project. We think it is likely the user actually intended to Send/Receive that project rather than obtaining
		/// a duplicate. This message thus typically tells him how to do so, in the particular client program. May also be empty.</param>
		/// <returns>
		/// A CloneResult that provides the clone results (e.g., success or failure) and the actual clone location (null if not created).
		/// </returns>
		public CloneResult GetSharedProjectUsing(Form parent, string baseProjectDirForNewClone, string preferredClonedFolderName,
			Func<string, bool> projectFilter, string hubQuery, string baseProjectDirInWhichToSearchForRepositories, string lowerLevelRepoPath,
			string howToSendReceiveMessageText)
		{
			Guard.AgainstNull(parent, "parent");
			Guard.AgainstNullOrEmptyString(baseProjectDirForNewClone, "baseProjectDirForNewClone");
			Guard.AgainstNullOrEmptyString(baseProjectDirInWhichToSearchForRepositories, "baseProjectDirInWhichToSearchForRepositories");
			if (preferredClonedFolderName == string.Empty)
				preferredClonedFolderName = null;

			Dictionary<string, List<string>> existingCopies;
			Dictionary<string, string> existingRepositories;
			try
			{
				existingCopies = ExtantRepoCopies(baseProjectDirInWhichToSearchForRepositories, lowerLevelRepoPath);
				existingRepositories = NameOneCopyOfEach(existingCopies);
			}
			catch (ApplicationException e)
			{
				// FLEx issue LT-14301: one reason we may throw is that we can't get the identifier of some project because we don't have
				// sufficient permissions.

				// We think this will be very rare...try to get an automatic notification if it happens.
				UsageReporter.SendEvent("UnusualProblems", "Chorus", "ExtantRepoIdentifiersFailed", null, 0);

				MessageBox.Show(
					string.Format(LocalizationManager.GetString("Messages.CantGetInfo",
						"You can't get a project from a colleague at present, because some required information about the projects you already have is unavailable. "
				+ "This may be because you don't have permission to access a file in one of the projects in {0}.\n\n"
				+ "You will probably need technical support to resolve this problem. The following information may be helpful to tech support:") + "\n\n{1}",
						baseProjectDirInWhichToSearchForRepositories, e.Message),
						LocalizationManager.GetString("Messages.CantGetProject", "Cannot get project"));
				return new CloneResult(null, CloneStatus.NotCreated);
			}
			var existingProjectNames = new HashSet<string>(from dir in Directory.GetDirectories(baseProjectDirInWhichToSearchForRepositories) select Path.GetFileName(dir));

			// "existingRepositoryIdentifiers" is currently not used, but the expectation is that the various models/views could use it how they see fit.
			// "Seeing fit' may mean to warn the user they already have some repository, or as a filter to not show ones that already exist.
			// What to do with the list of extant repos is left up to a view+model pair.

			var result = new CloneResult(null, CloneStatus.NotCreated);
			var choiceBeforeDownload = ExistingCopyChoice.None;
			string copyChosenBeforeDownload = null;

			// Select basic source type.
			using (var getSharedProjectDlg = new GetSharedProjectDlg())
			{
				getSharedProjectDlg.InitFromModel(this);
				getSharedProjectDlg.ShowDialog(parent);
				if (getSharedProjectDlg.DialogResult != DialogResult.OK)
				{
					return result;
				}
			}

			// Make clone from some source.
			switch (RepositorySource)
			{
				case ExtantRepoSource.Internet:
					var cloneFromInternetModel = new GetCloneFromInternetModel(baseProjectDirForNewClone)
						{
							LocalFolderName = preferredClonedFolderName,
							ExistingCopies = OfferExistingCopyChoice ? existingCopies : null,
							ExistingCopiesFolder = baseProjectDirInWhichToSearchForRepositories,
							ReasonCopyCannotBeReplaced = ReasonCopyCannotBeReplaced
						};
					using (var cloneFromInternetDialog = new GetCloneFromInternetDialog(cloneFromInternetModel))
					{
						var dialogResult = cloneFromInternetDialog.ShowDialog(parent);
						choiceBeforeDownload = cloneFromInternetModel.ExistingCopyChoice;
						copyChosenBeforeDownload = cloneFromInternetModel.ChosenExistingCopy;
						if (dialogResult == DialogResult.OK && choiceBeforeDownload == ExistingCopyChoice.OpenExistingCopy)
						{
							return new CloneResult(cloneFromInternetModel.ChosenExistingCopy, CloneStatus.Created,
								ExistingCopyChoice.OpenExistingCopy);
						}
						result = GetResult(dialogResult, cloneFromInternetDialog.PathToNewlyClonedFolder);
					}
					break;

				case ExtantRepoSource.ChorusHub:
					var getCloneFromChorusHubModel = new GetCloneFromChorusHubModel(baseProjectDirForNewClone)
					{
						ProjectFilter = hubQuery,
						ExistingProjects = existingProjectNames,
						ExistingRepositoryIdentifiers = existingRepositories
					};

					using (var getCloneFromChorusHubDialog = new GetCloneFromChorusHubDialog(getCloneFromChorusHubModel))
					{
						var dlgResult = getCloneFromChorusHubDialog.ShowDialog(parent);
						if (dlgResult == DialogResult.OK && !getCloneFromChorusHubModel.CloneSucceeded)
						{
							// User clicked OK, but clone failed. Pass anything other than OK or Cancel to get CloneStatus.NotCreated
							dlgResult = DialogResult.Abort;
						}
						result = GetResult(dlgResult, getCloneFromChorusHubDialog.PathToNewlyClonedFolder);
					}
					break;

				case ExtantRepoSource.Usb:
					using (var cloneFromUsbDialog = new GetCloneFromUsbDialog(baseProjectDirForNewClone))
					{
						cloneFromUsbDialog.Model.ProjectFilter = projectFilter ?? DefaultProjectFilter;
						cloneFromUsbDialog.Model.ReposInUse = existingRepositories;
						cloneFromUsbDialog.Model.ExistingProjects = existingProjectNames;
						// USB repositories have already been checked for to see if the same repo has already been cloned; return before this check
						return GetResult(cloneFromUsbDialog.ShowDialog(parent), cloneFromUsbDialog.PathToNewlyClonedFolder);
					}

			}
			if (result.CloneStatus != CloneStatus.Created)
				return result;
			// The user already chose what this download is for, knowing they had this project.
			if (choiceBeforeDownload != ExistingCopyChoice.None)
				return new CloneResult(result.ActualLocation, CloneStatus.Created, choiceBeforeDownload, copyChosenBeforeDownload);

			// The server could not say what it held before the download, so check what arrived.
			var identifier = new HgRepository(result.ActualLocation, new NullProgress()).Identifier;
			if (identifier == null)
				return result;
			if (!existingCopies.TryGetValue(identifier, out var copiesOfThisRepo))
			{
				if (!OfferExistingCopyChoice)
					return result;
				// Copies with other history that sync with the same server project are from before it was reset.
				var olderCopies = ServerProjectKey.CopiesFromBeforeReset(existingCopies, identifier,
					ServerProjectKey.ForRepository(result.ActualLocation));
				if (olderCopies.Count == 0)
					return result;
				using (var choiceDialog = new ExistingCopyChoiceDialog(olderCopies, baseProjectDirInWhichToSearchForRepositories,
					ReasonCopyCannotBeReplaced, fromBeforeReset: true))
				{
					choiceDialog.ShowDialog(parent);
					return ResolveDownloadedCopy(result.ActualLocation, choiceDialog.Choice, choiceDialog.ChosenCopy);
				}
			}

			if (!OfferExistingCopyChoice)
			{
				using (var warningDlg = new DuplicateProjectWarningDialog())
					warningDlg.Run(existingRepositories[identifier], howToSendReceiveMessageText);
				Directory.Delete(result.ActualLocation, true);
				return new CloneResult(null, CloneStatus.NotCreated);
			}

			using (var choiceDialog = new ExistingCopyChoiceDialog(copiesOfThisRepo, baseProjectDirInWhichToSearchForRepositories,
				ReasonCopyCannotBeReplaced))
			{
				choiceDialog.ShowDialog(parent);
				return ResolveDownloadedCopy(result.ActualLocation, choiceDialog.Choice, choiceDialog.ChosenCopy);
			}
		}

		/// <summary>
		/// Applies the user's answer to a download that turned out to be a project already on this
		/// computer: opening the existing copy deletes the download; replacing a copy or keeping a
		/// separate one keeps the download where it is, under the name the user gave; and no choice
		/// (cancel) deletes it.
		/// </summary>
		internal static CloneResult ResolveDownloadedCopy(string downloadedFolder, ExistingCopyChoice choice, string chosenCopy)
		{
			switch (choice)
			{
				case ExistingCopyChoice.OpenExistingCopy:
					Directory.Delete(downloadedFolder, true);
					return new CloneResult(chosenCopy, CloneStatus.Created, ExistingCopyChoice.OpenExistingCopy, chosenCopy);
				case ExistingCopyChoice.ReplaceExistingCopy:
					return new CloneResult(downloadedFolder, CloneStatus.Created, choice, chosenCopy);
				case ExistingCopyChoice.MakeSeparateCopy:
				case ExistingCopyChoice.MakeSeparateCopyWithoutSendReceive:
					return new CloneResult(downloadedFolder, CloneStatus.Created, choice);
				default:
					Directory.Delete(downloadedFolder, true);
					return new CloneResult(null, CloneStatus.Cancelled);
			}
		}

		internal static CloneResult GetResult(DialogResult dialogResult, string cloneLocation)
		{
			CloneStatus cloneStatus;
			switch (dialogResult)
			{
				default:
					cloneStatus = CloneStatus.NotCreated;
					break;
				case DialogResult.Cancel:
					cloneStatus = CloneStatus.Cancelled;
					break;
				case DialogResult.OK:
					cloneStatus = CloneStatus.Created;
					break;
			}

			return new CloneResult(cloneStatus == CloneStatus.Created ? cloneLocation : null, cloneStatus);
		}

		internal static bool DefaultProjectFilter(string path)
		{
			return true;
		}

		/// <summary>
		/// Maps each repository identifier found to the name of one folder holding it. When several
		/// folders hold the same repository, the last one found is named; use
		/// <see cref="ExtantRepoCopies"/> to get them all.
		/// </summary>
		public static Dictionary<string, string> ExtantRepoIdentifiers(string baseProjectDirInWhichToSearchForRepositories, string lowerLevelRepoPath)
		{
			return NameOneCopyOfEach(ExtantRepoCopies(baseProjectDirInWhichToSearchForRepositories, lowerLevelRepoPath));
		}

		private static Dictionary<string, string> NameOneCopyOfEach(Dictionary<string, List<string>> extantRepoCopies)
		{
			return extantRepoCopies.ToDictionary(copies => copies.Key, copies => Path.GetFileName(copies.Value.Last()));
		}

		/// <summary>
		/// Maps each repository identifier found to the full path of every folder holding that
		/// repository, in the order found. Searches each folder directly under
		/// <paramref name="baseProjectDirInWhichToSearchForRepositories"/> and, when
		/// <paramref name="lowerLevelRepoPath"/> is given, each folder under that subfolder of them.
		/// </summary>
		/// <exception cref="ApplicationException">A repository's identifier could not be read,
		/// for example for lack of permission.</exception>
		public static Dictionary<string, List<string>> ExtantRepoCopies(string baseProjectDirInWhichToSearchForRepositories, string lowerLevelRepoPath)
		{
			var extantRepoCopies = new Dictionary<string, List<string>>();

			foreach (var potentialRepoContainingFolder in Directory.GetDirectories(baseProjectDirInWhichToSearchForRepositories, "*", SearchOption.TopDirectoryOnly))
			{
				var hgfolder = Path.Combine(potentialRepoContainingFolder, ".hg");
				if (Directory.Exists(hgfolder))
				{
					RecordRepo(potentialRepoContainingFolder, extantRepoCopies);
				}

				if (string.IsNullOrWhiteSpace(lowerLevelRepoPath))
					continue;
				var lowerLevelRepoFolder = Path.Combine(potentialRepoContainingFolder, lowerLevelRepoPath);
				if (!Directory.Exists(lowerLevelRepoFolder))
					continue;

				foreach (var sharedFolder in Directory.GetDirectories(lowerLevelRepoFolder, "*", SearchOption.TopDirectoryOnly))
				{
					hgfolder = Path.Combine(sharedFolder, ".hg");
					if (Directory.Exists(hgfolder))
					{
						RecordRepo(sharedFolder, extantRepoCopies);
					}
				}
			}
			return extantRepoCopies;
		}

		private static void RecordRepo(string repoContainingFolder, Dictionary<string, List<string>> extantRepoCopies)
		{
			var identifier = new HgRepository(repoContainingFolder, new NullProgress()).Identifier;
			if (identifier == null)
				return;
			if (!extantRepoCopies.TryGetValue(identifier, out var copies))
				extantRepoCopies[identifier] = copies = new List<string>();
			copies.Add(repoContainingFolder);
		}

	}

	/// <summary>
	/// An enumeration of the possible repository sources.
	/// </summary>
	public enum ExtantRepoSource
	{
		/// <summary>Get a clone from the internet</summary>
		Internet,
		/// <summary>Get a clone from a USB drive</summary>
		Usb,
		/// <summary>Get a clone from ChorusHub</summary>
		ChorusHub
	}

}