// Copyright (c) 2026 SIL International
// This software is licensed under the MIT License (http://opensource.org/licenses/MIT)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using L10NSharp;

namespace Chorus.UI.Clone
{
	/// <summary>
	/// Tells the user that the project they are getting is already on this computer, lists every
	/// copy, and asks whether to open one of those copies or to get a separate practice copy.
	/// </summary>
	public class ExistingCopyChoiceDialog : Form
	{
		private const int MaxVisibleCopies = 5;
		private readonly ListView _copiesList;
		private readonly RadioButton _openCopyButton;
		private readonly RadioButton _practiceCopyButton;

		/// <param name="existingCopies">Full paths of the folders that hold the repository; at least one.</param>
		/// <param name="projectsFolder">The folder that was searched for the copies. Each copy is listed
		/// under the name of the project folder inside it that holds the copy; when null, or when a copy
		/// is not inside it, under the copy's own folder name.</param>
		public ExistingCopyChoiceDialog(IReadOnlyList<string> existingCopies, string projectsFolder = null)
		{
			if (existingCopies == null || existingCopies.Count == 0)
				throw new ArgumentException("At least one existing copy is required.", nameof(existingCopies));

			Text = LocalizationManager.GetString("ExistingCopyChoiceDialog.Title",
				"You already have this project");
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MaximizeBox = false;
			MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			AutoScaleMode = AutoScaleMode.Font;
			AutoSize = true;
			AutoSizeMode = AutoSizeMode.GrowAndShrink;
			Padding = new Padding(12);

			var layout = new TableLayoutPanel
			{
				ColumnCount = 1,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				Dock = DockStyle.Fill
			};

			layout.Controls.Add(new Label
			{
				AutoSize = true,
				MaximumSize = new Size(480, 0),
				Margin = new Padding(0, 0, 0, 6),
				Text = existingCopies.Count == 1
					? LocalizationManager.GetString("ExistingCopyChoiceDialog.OneCopy",
						"This project is already on this computer:")
					: LocalizationManager.GetString("ExistingCopyChoiceDialog.SeveralCopies",
						"This project is already on this computer, in more than one place. Choose the copy to open:")
			});

			_copiesList = new ListView
			{
				View = View.Details,
				FullRowSelect = true,
				HideSelection = false,
				MultiSelect = false,
				HeaderStyle = ColumnHeaderStyle.Nonclickable,
				ShowItemToolTips = true,
				Size = new Size(480, 120),
				Margin = new Padding(0, 0, 0, 12)
			};
			_copiesList.Columns.Add(LocalizationManager.GetString("ExistingCopyChoiceDialog.NameColumn", "Name"), 300);
			_copiesList.Columns.Add(LocalizationManager.GetString("ExistingCopyChoiceDialog.ChangedColumn", "Last changed"), 140);
			var copiesByProject = existingCopies
				.Select(copy => new { Copy = copy, Project = ProjectFolder(copy, projectsFolder) })
				.Select(entry => new { entry.Copy, entry.Project, LastChanged = LastChanged(entry.Project) })
				.OrderByDescending(entry => entry.LastChanged);
			foreach (var entry in copiesByProject)
			{
				_copiesList.Items.Add(new ListViewItem(new[]
				{
					Path.GetFileName(entry.Project),
					entry.LastChanged == DateTime.MinValue ? string.Empty : entry.LastChanged.ToString("g")
				}) { Tag = entry.Copy, ToolTipText = entry.Copy });
			}
			_copiesList.Items[0].Selected = true;
			layout.Controls.Add(_copiesList);

			layout.Controls.Add(new Label
			{
				AutoSize = true,
				Margin = new Padding(0, 0, 0, 6),
				Text = LocalizationManager.GetString("ExistingCopyChoiceDialog.Question",
					"What would you like to do?")
			});

			_openCopyButton = AddChoice(layout,
				LocalizationManager.GetString("ExistingCopyChoiceDialog.OpenCopy", "Open my copy"),
				LocalizationManager.GetString("ExistingCopyChoiceDialog.OpenCopyDetail",
					"Nothing is downloaded. Afterwards, use Send/Receive to get your team's latest changes."));
			_openCopyButton.Checked = true;
			_practiceCopyButton = AddChoice(layout,
				LocalizationManager.GetString("ExistingCopyChoiceDialog.PracticeCopy", "Get a separate practice copy"),
				LocalizationManager.GetString("ExistingCopyChoiceDialog.PracticeCopyDetail",
					"Changes you make in the practice copy are NOT shared with your team."));
			_openCopyButton.CheckedChanged += (sender, args) => _copiesList.Enabled = _openCopyButton.Checked;

			var buttons = new FlowLayoutPanel
			{
				FlowDirection = FlowDirection.RightToLeft,
				AutoSize = true,
				Dock = DockStyle.Fill,
				Margin = new Padding(0, 12, 0, 0)
			};
			var cancelButton = new Button
			{
				Text = LocalizationManager.GetString("Common.Cancel", "&Cancel"),
				DialogResult = DialogResult.Cancel,
				AutoSize = true
			};
			var continueButton = new Button
			{
				Text = LocalizationManager.GetString("ExistingCopyChoiceDialog.Continue", "C&ontinue"),
				DialogResult = DialogResult.OK,
				AutoSize = true
			};
			buttons.Controls.Add(cancelButton);
			buttons.Controls.Add(continueButton);
			layout.Controls.Add(buttons);

			Controls.Add(layout);
			AcceptButton = continueButton;
			CancelButton = cancelButton;
		}

		/// <summary>The list of copies, for tests that check every copy is visible.</summary>
		internal ListView CopiesList => _copiesList;

		/// <inheritdoc />
		protected override void OnLoad(EventArgs e)
		{
			FitCopiesList();
			base.OnLoad(e);
		}

		/// <summary>
		/// Sizes the list of copies from its real header and row heights, which depend on the
		/// font and the screen's scaling, so that up to <see cref="MaxVisibleCopies"/> copies show
		/// without scrolling, and widens the Name column to fill the rest of the list's width.
		/// </summary>
		private void FitCopiesList()
		{
			// The list has a 3D border; measuring it from the list itself would also count any scrollbar.
			var border = SystemInformation.Border3DSize;
			var scrollsUpAndDown = _copiesList.Items.Count > MaxVisibleCopies;
			var rowsWidth = _copiesList.Width - 2 * border.Width
				- (scrollsUpAndDown ? SystemInformation.VerticalScrollBarWidth : 0);
			var nameColumn = _copiesList.Columns[0];
			var otherColumnsWidth = _copiesList.Columns.Cast<ColumnHeader>()
				.Where(column => column != nameColumn).Sum(column => column.Width);
			nameColumn.Width = Math.Max(rowsWidth - otherColumnsWidth, 60);

			var firstRow = _copiesList.GetItemRect(0);
			var visibleRows = Math.Min(_copiesList.Items.Count, MaxVisibleCopies);
			_copiesList.Height = firstRow.Top + firstRow.Height * visibleRows + 2 * border.Height;
		}

		/// <summary>
		/// The user's choice once the dialog closes with <see cref="DialogResult.OK"/>; otherwise
		/// <see cref="ExistingCopyChoice.None"/>.
		/// </summary>
		public ExistingCopyChoice Choice
		{
			get
			{
				if (DialogResult != DialogResult.OK)
					return ExistingCopyChoice.None;
				return _openCopyButton.Checked ? ExistingCopyChoice.OpenExistingCopy : ExistingCopyChoice.MakePracticeCopy;
			}
		}

		/// <summary>The full path of the copy chosen for <see cref="ExistingCopyChoice.OpenExistingCopy"/>.</summary>
		public string ChosenCopy => _copiesList.SelectedItems.Count > 0
			? (string)_copiesList.SelectedItems[0].Tag
			: (string)_copiesList.Items[0].Tag;

		/// <summary>
		/// The project folder that holds <paramref name="copy"/>: the folder directly inside
		/// <paramref name="projectsFolder"/> that contains it, so that a repository kept inside a
		/// project (such as a LIFT repository) is named after that project. The copy itself when
		/// <paramref name="projectsFolder"/> is null or does not contain it.
		/// </summary>
		internal static string ProjectFolder(string copy, string projectsFolder)
		{
			var separators = new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
			var copyFolder = copy.TrimEnd(separators);
			if (string.IsNullOrEmpty(projectsFolder))
				return copyFolder;
			var root = projectsFolder.TrimEnd(separators) + Path.DirectorySeparatorChar;
			if (!copyFolder.StartsWith(root, StringComparison.OrdinalIgnoreCase))
				return copyFolder;
			var projectName = copyFolder.Substring(root.Length).Split(separators)[0];
			return projectName.Length == 0 ? copyFolder : root + projectName;
		}

		/// <summary>
		/// When the copy's own data last changed: the newest write time of the files directly in
		/// <paramref name="copyFolder"/>, or the folder's own time when it holds none.
		/// <see cref="DateTime.MinValue"/> when the folder cannot be read.
		/// </summary>
		internal static DateTime LastChanged(string copyFolder)
		{
			try
			{
				var files = Directory.GetFiles(copyFolder);
				return files.Length == 0
					? Directory.GetLastWriteTime(copyFolder)
					: files.Max(File.GetLastWriteTime);
			}
			catch (Exception)
			{
				return DateTime.MinValue;
			}
		}

		private static RadioButton AddChoice(TableLayoutPanel layout, string choice, string detail)
		{
			var button = new RadioButton { Text = choice, AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
			layout.Controls.Add(button);
			layout.Controls.Add(new Label
			{
				Text = detail,
				AutoSize = true,
				MaximumSize = new Size(460, 0),
				ForeColor = SystemColors.GrayText,
				Margin = new Padding(20, 0, 0, 4)
			});
			return button;
		}
	}
}
