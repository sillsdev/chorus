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
		{
			ActualLocation = actualLocation;
			CloneStatus = cloneStatus;
			ExistingCopyChoice = existingCopyChoice;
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
		/// Keep the downloaded copy as a separate practice copy. It still holds the shared
		/// history when returned; the client must remove that (the .hg folder) once it has built
		/// its own data, so that nothing done in the copy is shared.
		/// </summary>
		MakePracticeCopy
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

