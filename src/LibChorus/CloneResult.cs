// Copyright (c) 2015 SIL International
// This software is licensed under the MIT License (http://opensource.org/licenses/MIT)
using System;

namespace Chorus
{
	/// <summary>
	/// The results of a clone attempt.
	/// </summary>
	public class CloneResult
	{
		/// <summary>Constructor</summary>
		public CloneResult(string actualLocation, CloneStatus cloneStatus)
			: this(actualLocation, cloneStatus, ExistingCopyChoice.None)
		{
		}

		/// <summary>Constructor for a result shaped by the user's answer about a copy they already have.</summary>
		public CloneResult(string actualLocation, CloneStatus cloneStatus, ExistingCopyChoice existingCopyChoice)
			: this(actualLocation, cloneStatus, existingCopyChoice, null)
		{
		}

		/// <summary>
		/// Constructor for a result shaped by the user's answer about a copy they already have,
		/// naming the copy that answer chose.
		/// </summary>
		public CloneResult(string actualLocation, CloneStatus cloneStatus, ExistingCopyChoice existingCopyChoice,
			string chosenExistingCopy)
		{
			ActualLocation = actualLocation;
			CloneStatus = cloneStatus;
			ExistingCopyChoice = existingCopyChoice;
			ChosenExistingCopy = chosenExistingCopy;
		}

		/// <summary>Get the actual location of a clone. (May, or may not, be the same as the desired location.)</summary>
		public string ActualLocation { get; }
		/// <summary>Get the status of the clone attempt.</summary>
		public CloneStatus CloneStatus { get; }
		/// <summary>
		/// What the user chose on learning they already had a copy of the repository. Always
		/// <see cref="Chorus.ExistingCopyChoice.None"/> unless the client asked to offer that choice.
		/// </summary>
		public ExistingCopyChoice ExistingCopyChoice { get; }
		/// <summary>
		/// The repository folder of the copy already here that <see cref="ExistingCopyChoice"/>
		/// refers to: the copy to open or to replace. Null for the other choices.
		/// </summary>
		public string ChosenExistingCopy { get; }
	}

	/// <summary>
	/// The user's answer when the repository being obtained is already on this computer.
	/// </summary>
	public enum ExistingCopyChoice
	{
		/// <summary>No copy was found, or the client did not offer the choice.</summary>
		None,
		/// <summary>
		/// Use the copy already on this computer. Nothing is downloaded, and
		/// <see cref="CloneResult.ActualLocation"/> is that copy's repository folder with
		/// <see cref="CloneStatus.Created"/>.
		/// </summary>
		OpenExistingCopy,
		/// <summary>
		/// Use a fresh download instead of the copy already here. The download is in
		/// <see cref="CloneResult.ActualLocation"/>, under the name the user gave, and
		/// <see cref="CloneResult.ChosenExistingCopy"/> is the copy to replace. The client does the
		/// replacing, so that it can keep what only that computer has; the old copy is untouched
		/// until then.
		/// </summary>
		ReplaceExistingCopy,
		/// <summary>
		/// Keep the download as a separate copy that also uses Send/Receive, under the name the
		/// user gave. The client has nothing more to do.
		/// </summary>
		MakeSeparateCopy,
		/// <summary>
		/// Keep the download as a separate copy with Send/Receive turned off, for practice. It
		/// still holds the shared history when returned; the client must remove that (the .hg
		/// folder) once it has built its own data, so that nothing done in the copy is shared.
		/// </summary>
		MakeSeparateCopyWithoutSendReceive
	}

	/// <summary>
	/// An indication of the success/failure of the clone attempt.
	/// </summary>
	public enum CloneStatus
	{
		/// <summary>The clone was made</summary>
		Created,
		/// <summary>The clone operation was cancelled</summary>
		Cancelled,
		/// <summary>The clone could not be created</summary>
		NotCreated
	}
}

