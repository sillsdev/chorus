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
