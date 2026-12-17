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
			// The user may now ask for a different project, so an earlier existing-copy answer no longer applies.
			RecordExistingCopyChoice(ExistingCopyChoice.None, null);
		}

		/// <summary>
		/// The repositories already on this computer, as from
		/// <see cref="GetSharedProjectModel.ExtantRepoCopies"/>. When set, the dialog asks the
		/// server for the repository's identifier before downloading, and offers
		/// <see cref="Chorus.ExistingCopyChoice"/> if a copy is found. Null leaves the download as it was.
		/// A caller that sets this must read <see cref="ExistingCopyChoice"/> once the dialog closes:
		/// for <see cref="Chorus.ExistingCopyChoice.OpenExistingCopy"/> the dialog closes with OK but
		/// nothing was downloaded, and <see cref="ChosenExistingCopy"/> names the copy to open.
		/// </summary>
		public Dictionary<string, List<string>> ExistingCopies { get; set; }

		/// <summary>
		/// The folder that was searched for <see cref="ExistingCopies"/>. The choice dialog names
		/// each copy after the project folder inside it that holds the copy.
		/// </summary>
		public string ExistingCopiesFolder { get; set; }

		/// <summary>
		/// When set, the choice also offers to replace a copy, as
		/// <see cref="GetSharedProjectModel.ReasonCopyCannotBeReplaced"/> describes.
		/// </summary>
		public Func<string, string> ReasonCopyCannotBeReplaced { get; set; }

		/// <summary>The user's answer when a copy was found; <see cref="Chorus.ExistingCopyChoice.None"/> otherwise.</summary>
		public ExistingCopyChoice ExistingCopyChoice { get; private set; }

		/// <summary>
		/// The full path of the copy to open or to replace, for
		/// <see cref="Chorus.ExistingCopyChoice.OpenExistingCopy"/> and
		/// <see cref="Chorus.ExistingCopyChoice.ReplaceExistingCopy"/>; null otherwise.
		/// </summary>
		public string ChosenExistingCopy { get; private set; }

		/// <summary>True when the repository should be checked for an existing copy before it is downloaded.</summary>
		internal bool ShouldCheckForExistingCopy => ExistingCopies != null && ExistingCopies.Count > 0
			&& ExistingCopyChoice == ExistingCopyChoice.None;

		/// <summary>
		/// Asks the server which repository <see cref="ServerSettingsModel.URL"/> holds, and returns
		/// every copy of it already on this computer; failing that, every copy of the same server
		/// project from before it was reset there, which has other history. Empty when there is none
		/// or the server cannot say; a download then goes ahead and is checked once it arrives.
		/// </summary>
		internal ExistingCopiesFound FindExistingCopiesOfRemote()
		{
			_progress.WriteMessage(LocalizationManager.GetString("Messages.CheckingForExistingCopy",
				"Checking whether this project is already on this computer..."));
			var identifier = HgRepository.GetRemoteIdentifier(CreateRepositoryAddress(URL), ParentDirectoryToPutCloneIn, _progress);
			if (identifier == null)
				return ExistingCopiesFound.None;
			if (ExistingCopies.TryGetValue(identifier, out var copies))
				return new ExistingCopiesFound(copies, false);
			var serverProject = ServerProjectKey.For(URL);
			var olderCopies = serverProject == null
				? new List<string>()
				: ServerProjectKey.CopiesFromBeforeReset(ExistingCopies, identifier, new[] { serverProject });
			return olderCopies.Count > 0 ? new ExistingCopiesFound(olderCopies, true) : ExistingCopiesFound.None;
		}

		/// <summary>
		/// Records the user's answer. Anything downloaded goes under the name the user gave, which
		/// is already checked not to be in use, even when it will replace a copy.
		/// </summary>
		internal void RecordExistingCopyChoice(ExistingCopyChoice choice, string chosenCopy)
		{
			ExistingCopyChoice = choice;
			ChosenExistingCopy = choice == ExistingCopyChoice.OpenExistingCopy
				|| choice == ExistingCopyChoice.ReplaceExistingCopy ? chosenCopy : null;
		}
	}

	/// <summary>The copies of a project found on this computer, and whether they are from before a reset.</summary>
	internal sealed class ExistingCopiesFound
	{
		internal static readonly ExistingCopiesFound None = new ExistingCopiesFound(Array.Empty<string>(), false);

		internal ExistingCopiesFound(IReadOnlyList<string> copies, bool fromBeforeReset)
		{
			Copies = copies;
			FromBeforeReset = fromBeforeReset;
		}

		/// <summary>Full paths of the copies' repository folders.</summary>
		internal IReadOnlyList<string> Copies { get; }

		/// <summary>
		/// True when the copies have other history than the server's but sync with the same server
		/// project: they are from before the project was reset there, and can no longer Send/Receive with it.
		/// </summary>
		internal bool FromBeforeReset { get; }
	}
}
