using System;
using System.Collections.Generic;
using System.Media;
using System.Threading;
using L10NSharp;
using SIL.Progress;
using SIL.Reporting;
using Chorus.Model;
using Chorus.Utilities;
using Chorus.VcsDrivers.Mercurial;

namespace Chorus.UI.Clone
{
	public class GetCloneFromInternetModel : InternetCloneSettingsModel
	{
		// ReSharper disable once UnusedMember.Global (used by clients)
		public GetCloneFromInternetModel()
		{
			ShowCloneOnlyControls = false;
		}

		public GetCloneFromInternetModel(string parentDirectoryToPutCloneIn): base(parentDirectoryToPutCloneIn)
		{
			ShowCloneOnlyControls = true;
		}

		public bool ShowCloneOnlyControls { get; }

		public bool CancelRequested
		{
			get => _progress.CancelRequested;
			set => _progress.CancelRequested = value;
		}

		public IProgressIndicator ProgressIndicator
		{
			get => _progress.ProgressIndicator;
			set => _progress.ProgressIndicator = value;
		}

		public SynchronizationContext UIContext
		{
			get => _progress.SyncContext;
			set => _progress.SyncContext = value;
		}

		///<returns>true if successful; false if failed</returns>
		public override bool SetRepositoryAddress()
		{
			try
			{
				return base.SetRepositoryAddress();
			}
			catch (Exception error)
			{
				_progress.WriteError(error.Message);
				return false;
			}
		}

		public override void DoClone()
		{
			try
			{
				base.DoClone();
				using (var player = new SoundPlayer(Properties.Resources.finishedSound))
				{
					player.PlaySync();
				}
			}
			catch (Exception error)
			{
				using (var player = new SoundPlayer(Properties.Resources.errorSound))
				{
					player.PlaySync();
				}
				if (error is RepositoryAuthorizationException)
				{
					_progress.WriteError(LocalizationManager.GetString("Messages.ServerRejectedLogon", "The server {0} did not accept the request of {1} to clone {2}."), Host, Username, ProjectId);
					ErrorReport.NotifyUserOfProblem(LocalizationManager.GetString("Messages.RejectedLogonDetails", "The server ({0}) rejected the project name ({1}), username ({2}), or password (sorry, it didn't tell us which one). Make sure that each of these is correct, and that '{2}' is a member of the '{1}' project, with permission to read data."),
						Host, ProjectId, Username);
				}

				else if (error is HgCommonException)
				{
					_progress.WriteError(error.Message);
					ErrorReport.NotifyUserOfProblem(error.Message);
				}
				else if (error is UserCancelledException)
				{
					_progress.WriteMessage(error.Message);
				}
				else
				{
					_progress.WriteError(error.Message);
				}
			}
		}

		public void Click_FixSettingsButton()
		{
			_progress.CancelRequested = false;
		}

		/// <summary>
		/// The repositories already on this computer, as from
		/// <see cref="GetSharedProjectModel.ExtantRepoCopies"/>. When set, the dialog asks the
		/// server for the repository's identifier before downloading, and offers
		/// <see cref="Chorus.ExistingCopyChoice"/> if a copy is found. Null leaves the download as it was.
		/// </summary>
		public Dictionary<string, List<string>> ExistingCopies { get; set; }

		/// <summary>The user's answer when a copy was found; <see cref="Chorus.ExistingCopyChoice.None"/> otherwise.</summary>
		public ExistingCopyChoice ExistingCopyChoice { get; private set; }

		/// <summary>The full path of the copy to open, for <see cref="Chorus.ExistingCopyChoice.OpenExistingCopy"/>.</summary>
		public string ChosenExistingCopy { get; private set; }

		/// <summary>True when the repository should be checked for an existing copy before it is downloaded.</summary>
		internal bool ShouldCheckForExistingCopy => ExistingCopies != null && ExistingCopies.Count > 0
			&& ExistingCopyChoice == ExistingCopyChoice.None;

		/// <summary>
		/// Asks the server which repository <see cref="ServerSettingsModel.URL"/> holds, and returns
		/// every copy of it already on this computer. Empty when there is none or the server cannot
		/// say; a download then goes ahead and is checked once it arrives.
		/// </summary>
		internal IReadOnlyList<string> FindExistingCopiesOfRemote()
		{
			_progress.WriteMessage("Checking whether this project is already on this computer...");
			var identifier = HgRepository.GetRemoteIdentifier(CreateRepositoryAddress(URL), ParentDirectoryToPutCloneIn, _progress);
			return identifier != null && ExistingCopies.TryGetValue(identifier, out var copies)
				? copies
				: (IReadOnlyList<string>)Array.Empty<string>();
		}

		/// <summary>
		/// Records the user's answer. A practice copy downloads into a folder named apart from
		/// the existing copies, so the two are easy to tell apart.
		/// </summary>
		internal void RecordExistingCopyChoice(ExistingCopyChoice choice, string chosenCopy)
		{
			ExistingCopyChoice = choice;
			ChosenExistingCopy = choice == ExistingCopyChoice.OpenExistingCopy ? chosenCopy : null;
			if (choice == ExistingCopyChoice.MakePracticeCopy)
				LocalFolderName = PracticeCopyFolderName(LocalFolderName);
		}

		/// <summary>The folder name for a practice copy of the project in <paramref name="folderName"/>.</summary>
		internal static string PracticeCopyFolderName(string folderName)
		{
			return string.Format(LocalizationManager.GetString("Messages.PracticeCopyFolderName", "{0} - practice"),
				folderName);
		}
	}
}
