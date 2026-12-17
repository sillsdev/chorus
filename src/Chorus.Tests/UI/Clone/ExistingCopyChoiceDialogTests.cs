// Copyright (c) 2026 SIL International
// This software is licensed under the MIT License (http://opensource.org/licenses/MIT)
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Chorus.UI.Clone;
using NUnit.Framework;
using SIL.TestUtilities;

namespace Chorus.Tests.UI.Clone
{
	[TestFixture]
	[Apartment(ApartmentState.STA)]
	[Category("RequiresUI")]
	public class ExistingCopyChoiceDialogTests
	{
		// Chorus's host applications turn visual styles on, which makes the list's header taller.
		[OneTimeSetUp]
		public void TurnOnVisualStylesAsTheHostApplicationsDo()
		{
			Application.EnableVisualStyles();
		}

		// One copy is the usual case; six is more than the list shows without scrolling.
		[TestCase(1, 1)]
		[TestCase(2, 2)]
		[TestCase(6, 5)]
		public void CopiesList_Shown_ShowsUpToFiveCopiesWithNoSidewaysScrolling(int copyCount, int expectedVisibleRows)
		{
			using (var parentFolder = new TemporaryFolder("ExistingCopyChoiceDialogTests"))
			{
				var copies = Enumerable.Range(1, copyCount).Select(number =>
				{
					var copy = Path.Combine(parentFolder.Path, "Zhire " + number);
					Directory.CreateDirectory(copy);
					return copy;
				}).ToList();

				using (var dialog = new ExistingCopyChoiceDialog(copies))
				{
					dialog.StartPosition = FormStartPosition.Manual;
					dialog.Location = new Point(-4000, -4000);
					dialog.Show();
					var list = dialog.CopiesList;

					var visibleRows = Enumerable.Range(0, list.Items.Count)
						.Count(row => list.ClientRectangle.Contains(list.GetItemRect(row)));
					Assert.That(visibleRows, Is.EqualTo(expectedVisibleRows));
					Assert.That(list.Columns.Cast<ColumnHeader>().Sum(column => column.Width),
						Is.LessThanOrEqualTo(list.ClientSize.Width), "The columns should not need a sideways scrollbar.");
				}
			}
		}

		// A repository kept inside a project, such as a LIFT repository, is listed as that project.
		[Test]
		public void CopiesList_RepositoryInsideAProject_ShowsTheProjectAndKeepsThePathForOpening()
		{
			using (var projectsFolder = new TemporaryFolder("ExistingCopyChoiceDialogTests"))
			{
				var projectFolder = Path.Combine(projectsFolder.Path, "Zhire");
				var liftRepository = Path.Combine(projectFolder, "OtherRepositories", "Zhire_LIFT");
				Directory.CreateDirectory(liftRepository);
				var projectFile = Path.Combine(projectFolder, "Zhire.fwdata");
				File.WriteAllText(projectFile, "data");
				var projectChanged = new DateTime(2026, 3, 4, 15, 30, 0);
				File.SetLastWriteTime(projectFile, projectChanged);

				using (var dialog = new ExistingCopyChoiceDialog(new[] { liftRepository }, projectsFolder.Path))
				{
					var row = dialog.CopiesList.Items[0];

					Assert.That(row.Text, Is.EqualTo("Zhire"));
					Assert.That(row.SubItems[1].Text, Is.EqualTo(projectChanged.ToString("g")));
					Assert.That(row.ToolTipText, Is.EqualTo(liftRepository));
					Assert.That(dialog.ChosenCopy, Is.EqualTo(liftRepository));
				}
			}
		}

		[Test]
		public void Choice_WithoutAReplaceCheck_OffersOpenOrASeparateCopyWithOrWithoutSendReceive()
		{
			using (var projectsFolder = new TemporaryFolder("ExistingCopyChoiceDialogTests"))
			using (var dialog = ShowOffScreen(new[] { MakeCopy(projectsFolder, "Zhire") }, projectsFolder.Path, null))
			{
				Assert.That(dialog.ReplaceCopyButton, Is.Null, "replacing is offered only when the client says which copies can be");
				Assert.That(dialog.OpenCopyButton.Text, Is.EqualTo("Open my copy"));
				Assert.That(dialog.OpenCopyButton.Checked, Is.True);
				Assert.That(dialog.WithoutSendReceiveBox.Enabled, Is.False);

				dialog.SeparateCopyButton.Checked = true;
				Assert.That(dialog.WithoutSendReceiveBox.Enabled, Is.True);
				Assert.That(dialog.CopiesList.Enabled, Is.False, "the list chooses a copy to open or replace");
				dialog.DialogResult = DialogResult.OK;
				Assert.That(dialog.Choice, Is.EqualTo(ExistingCopyChoice.MakeSeparateCopy));

				dialog.WithoutSendReceiveBox.Checked = true;
				Assert.That(dialog.Choice, Is.EqualTo(ExistingCopyChoice.MakeSeparateCopyWithoutSendReceive));

				dialog.OpenCopyButton.Checked = true;
				Assert.That(dialog.Choice, Is.EqualTo(ExistingCopyChoice.OpenExistingCopy),
					"the Send/Receive box applies only to a separate copy");
			}
		}

		[Test]
		public void ReplaceCopy_FollowsTheChosenCopyAndShowsWhyOneCannotBeReplaced()
		{
			using (var projectsFolder = new TemporaryFolder("ExistingCopyChoiceDialogTests"))
			{
				var openInFieldWorks = MakeCopy(projectsFolder, "Zhire", new DateTime(2026, 3, 5));
				var replaceable = MakeCopy(projectsFolder, "Zhire old", new DateTime(2026, 3, 4));
				const string reason = "Close this project in FieldWorks first.";
				using (var dialog = ShowOffScreen(new[] { openInFieldWorks, replaceable }, projectsFolder.Path,
					copy => copy == openInFieldWorks ? reason : null))
				{
					Assume.That(dialog.ChosenCopy, Is.EqualTo(openInFieldWorks), "the newest copy is chosen first");
					Assert.That(dialog.OpenCopyButton.Text, Is.EqualTo("Open the selected copy"));
					Assert.That(dialog.ReplaceCopyButton.Text, Is.EqualTo("Replace the selected copy"));
					Assert.That(dialog.ReplaceCopyButton.Enabled, Is.False);
					Assert.That(dialog.ReplaceCopyDetail.Text, Is.EqualTo(reason));

					dialog.CopiesList.Items[1].Selected = true;
					Assert.That(dialog.ReplaceCopyButton.Enabled, Is.True);
					Assert.That(dialog.ReplaceCopyDetail.Text, Is.Not.EqualTo(reason));
					dialog.ReplaceCopyButton.Checked = true;
					dialog.DialogResult = DialogResult.OK;
					Assert.That(dialog.Choice, Is.EqualTo(ExistingCopyChoice.ReplaceExistingCopy));
					Assert.That(dialog.ChosenCopy, Is.EqualTo(replaceable));

					dialog.CopiesList.Items[0].Selected = true;
					Assert.That(dialog.Choice, Is.EqualTo(ExistingCopyChoice.OpenExistingCopy),
						"choosing a copy that cannot be replaced falls back to opening it");
				}
			}
		}

		private static string MakeCopy(TemporaryFolder projectsFolder, string name, DateTime? changed = null)
		{
			var copy = Path.Combine(projectsFolder.Path, name);
			Directory.CreateDirectory(copy);
			var file = Path.Combine(copy, name + ".fwdata");
			File.WriteAllText(file, "data");
			if (changed.HasValue)
				File.SetLastWriteTime(file, changed.Value);
			return copy;
		}

		// A copy from before a reset cannot Send/Receive with the project, so the dialog offers to replace it, not open it.
		[Test]
		public void FromBeforeReset_OffersReplaceFirstAndNoOpen()
		{
			using (var projectsFolder = new TemporaryFolder("ExistingCopyChoiceDialogTests"))
			using (var dialog = ShowOffScreen(new[] { MakeCopy(projectsFolder, "Zhire") }, projectsFolder.Path,
				copy => null, fromBeforeReset: true))
			{
				Assert.That(dialog.OpenCopyButton, Is.Null);
				Assert.That(dialog.Text, Is.EqualTo("You have an older copy of this project"));
				Assert.That(dialog.ReplaceCopyButton.Text, Is.EqualTo("Replace my old copy"));
				Assert.That(dialog.ReplaceCopyButton.Checked, Is.True);
				dialog.DialogResult = DialogResult.OK;
				Assert.That(dialog.Choice, Is.EqualTo(ExistingCopyChoice.ReplaceExistingCopy));
			}
		}

		[Test]
		public void FromBeforeReset_CopyCannotBeReplaced_OffersASeparateCopy()
		{
			using (var projectsFolder = new TemporaryFolder("ExistingCopyChoiceDialogTests"))
			using (var dialog = ShowOffScreen(new[] { MakeCopy(projectsFolder, "Zhire") }, projectsFolder.Path,
				copy => "Close this project in FieldWorks first.", fromBeforeReset: true))
			{
				Assert.That(dialog.ReplaceCopyButton.Enabled, Is.False);
				Assert.That(dialog.SeparateCopyButton.Checked, Is.True);
				dialog.DialogResult = DialogResult.OK;
				Assert.That(dialog.Choice, Is.EqualTo(ExistingCopyChoice.MakeSeparateCopy));
			}
		}

		private static ExistingCopyChoiceDialog ShowOffScreen(string[] copies, string projectsFolder,
			Func<string, string> reasonCopyCannotBeReplaced, bool fromBeforeReset = false)
		{
			var dialog = new ExistingCopyChoiceDialog(copies, projectsFolder, reasonCopyCannotBeReplaced, fromBeforeReset)
			{
				StartPosition = FormStartPosition.Manual,
				Location = new Point(-4000, -4000)
			};
			dialog.Show();
			return dialog;
		}

		[Test]
		public void ProjectFolder_NamesTheProjectThatHoldsTheCopy()
		{
			var projectsFolder = Path.Combine(Path.GetTempPath(), "Projects");
			var project = Path.Combine(projectsFolder, "Zhire");
			var liftRepository = Path.Combine(project, "OtherRepositories", "Zhire_LIFT");
			var elsewhere = Path.Combine(Path.GetTempPath(), "Elsewhere", "Zhire");

			Assert.That(ExistingCopyChoiceDialog.ProjectFolder(project, projectsFolder), Is.EqualTo(project));
			Assert.That(ExistingCopyChoiceDialog.ProjectFolder(project + Path.DirectorySeparatorChar,
				projectsFolder + Path.DirectorySeparatorChar), Is.EqualTo(project));
			Assert.That(ExistingCopyChoiceDialog.ProjectFolder(liftRepository, projectsFolder), Is.EqualTo(project));
			Assert.That(ExistingCopyChoiceDialog.ProjectFolder(elsewhere, projectsFolder), Is.EqualTo(elsewhere));
			Assert.That(ExistingCopyChoiceDialog.ProjectFolder(liftRepository, null), Is.EqualTo(liftRepository));
		}
	}
}
