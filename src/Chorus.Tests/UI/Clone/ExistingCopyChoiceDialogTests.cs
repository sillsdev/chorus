// Copyright (c) 2026 SIL International
// This software is licensed under the MIT License (http://opensource.org/licenses/MIT)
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
	}
}
