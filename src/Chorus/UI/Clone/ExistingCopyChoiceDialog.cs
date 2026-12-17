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
	/// copy, and asks whether to open one of those copies, replace it with a fresh download (when
	/// the client allows), or get a separate copy, with or without Send/Receive. For copies from
	/// before the project was reset on the server, which can no longer Send/Receive with it, it
	/// says so and does not offer to open them.
	/// </summary>
	public class ExistingCopyChoiceDialog : Form
	{
		private const int MaxVisibleCopies = 5;
		private readonly ListView _copiesList;
		private readonly RadioButton _openCopyButton;
		private readonly RadioButton _replaceCopyButton;
		private readonly Label _replaceCopyDetail;
		private readonly string _replaceCopyDetailText;
		private readonly RadioButton _separateCopyButton;
		private readonly CheckBox _withoutSendReceiveBox;
		private readonly Func<string, string> _reasonCopyCannotBeReplaced;

		/// <param name="existingCopies">Full paths of the folders that hold the repository; at least one.</param>
		/// <param name="projectsFolder">The folder that was searched for the copies. Each copy is listed
		/// under the name of the project folder inside it that holds the copy; when null, or when a copy
		/// is not inside it, under the copy's own folder name.</param>
		/// <param name="reasonCopyCannotBeReplaced">When set, the dialog also offers to replace the chosen
		/// copy; returns null when a copy can be replaced, or why not. When null, replacing is not offered.</param>
		/// <param name="fromBeforeReset">True when the copies are from before the project was reset on the
		/// server: they have other history and can no longer Send/Receive with it, so opening one is not
		/// offered, and replacing it is the first choice.</param>
		public ExistingCopyChoiceDialog(IReadOnlyList<string> existingCopies, string projectsFolder = null,
			Func<string, string> reasonCopyCannotBeReplaced = null, bool fromBeforeReset = false)
		{
			if (existingCopies == null || existingCopies.Count == 0)
				throw new ArgumentException("At least one existing copy is required.", nameof(existingCopies));
			_reasonCopyCannotBeReplaced = reasonCopyCannotBeReplaced;
			var offerReplace = reasonCopyCannotBeReplaced != null;
			// With several copies listed, the options act on the one chosen in the list.
			var severalCopies = existingCopies.Count > 1;

			Text = fromBeforeReset
				? LocalizationManager.GetString("ExistingCopyChoiceDialog.OlderCopyTitle", "You have an older copy of this project")
				: LocalizationManager.GetString("ExistingCopyChoiceDialog.Title", "You already have this project");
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
				Text = fromBeforeReset ? OlderCopiesPrompt(severalCopies, offerReplace) : CopiesPrompt(severalCopies, offerReplace)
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

			// A copy from before a reset can no longer Send/Receive with the project, so it is not offered for opening.
			if (!fromBeforeReset)
			{
				_openCopyButton = AddChoice(layout,
					severalCopies
						? LocalizationManager.GetString("ExistingCopyChoiceDialog.OpenSelectedCopy", "Open the selected copy")
						: LocalizationManager.GetString("ExistingCopyChoiceDialog.OpenCopy", "Open my copy"),
					LocalizationManager.GetString("ExistingCopyChoiceDialog.OpenCopyDetail",
						"Nothing is downloaded. Afterwards, use Send/Receive to get your team's latest changes."), out _);
			}
			if (offerReplace)
			{
				_replaceCopyDetailText = fromBeforeReset
					? LocalizationManager.GetString("ExistingCopyChoiceDialog.ReplaceOlderCopyDetail",
						"Downloads the project as it is on the server now, to use instead of your old copy. Changes in your old copy that were not sent before the reset will be lost.")
					: LocalizationManager.GetString("ExistingCopyChoiceDialog.ReplaceCopyDetail",
						"Downloads a fresh copy to use instead of yours. Changes in your copy that you haven't sent with Send/Receive will be lost.");
				_replaceCopyButton = AddChoice(layout,
					severalCopies
						? LocalizationManager.GetString("ExistingCopyChoiceDialog.ReplaceSelectedCopy", "Replace the selected copy")
						: fromBeforeReset
							? LocalizationManager.GetString("ExistingCopyChoiceDialog.ReplaceOlderCopy", "Replace my old copy")
							: LocalizationManager.GetString("ExistingCopyChoiceDialog.ReplaceCopy", "Replace my copy"),
					_replaceCopyDetailText, out _replaceCopyDetail);
			}
			_separateCopyButton = AddChoice(layout,
				LocalizationManager.GetString("ExistingCopyChoiceDialog.SeparateCopy", "Get a separate copy"),
				fromBeforeReset
					? LocalizationManager.GetString("ExistingCopyChoiceDialog.SeparateFromOlderCopyDetail",
						"Downloads the project as a new copy, and leaves your old copy as it is.")
					: LocalizationManager.GetString("ExistingCopyChoiceDialog.SeparateCopyDetail",
						"Only if you know you need a second copy: both use Send/Receive, so working in the wrong one can lose changes."),
				out _);
			(_openCopyButton ?? _replaceCopyButton ?? _separateCopyButton).Checked = true;
			_withoutSendReceiveBox = new CheckBox
			{
				Text = LocalizationManager.GetString("ExistingCopyChoiceDialog.WithoutSendReceive",
					"Disable Send/Receive for this copy"),
				AutoSize = true,
				Margin = new Padding(20, 0, 0, 0)
			};
			layout.Controls.Add(_withoutSendReceiveBox);
			layout.Controls.Add(DetailLabel(LocalizationManager.GetString("ExistingCopyChoiceDialog.WithoutSendReceiveDetail",
				"For practice: changes you make in this copy are not shared with your team."), 38));

			if (_openCopyButton != null)
				_openCopyButton.CheckedChanged += (sender, args) => UpdateChoiceControls();
			if (_replaceCopyButton != null)
				_replaceCopyButton.CheckedChanged += (sender, args) => UpdateChoiceControls();
			_separateCopyButton.CheckedChanged += (sender, args) => UpdateChoiceControls();
			_copiesList.SelectedIndexChanged += (sender, args) => UpdateChoiceControls();
			UpdateChoiceControls();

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

		/// <summary>The choices and the Send/Receive box, for tests.</summary>
		internal RadioButton OpenCopyButton => _openCopyButton;
		internal RadioButton ReplaceCopyButton => _replaceCopyButton;
		internal Label ReplaceCopyDetail => _replaceCopyDetail;
		internal RadioButton SeparateCopyButton => _separateCopyButton;
		internal CheckBox WithoutSendReceiveBox => _withoutSendReceiveBox;

		/// <summary>
		/// Keeps the controls consistent with the chosen option and copy: the list applies to
		/// opening or replacing, the Send/Receive box to a separate copy, and replacing is offered
		/// only for a copy the client says can be replaced, with its reason shown otherwise.
		/// </summary>
		private void UpdateChoiceControls()
		{
			_copiesList.Enabled = !_separateCopyButton.Checked;
			_withoutSendReceiveBox.Enabled = _separateCopyButton.Checked;
			if (_replaceCopyButton == null)
				return;
			var reason = _reasonCopyCannotBeReplaced(ChosenCopy);
			_replaceCopyButton.Enabled = reason == null;
			_replaceCopyDetail.Text = reason ?? _replaceCopyDetailText;
			if (reason != null && _replaceCopyButton.Checked)
				(_openCopyButton ?? _separateCopyButton).Checked = true;
		}

		private static string CopiesPrompt(bool severalCopies, bool offerReplace)
		{
			if (!severalCopies)
				return LocalizationManager.GetString("ExistingCopyChoiceDialog.OneCopy", "This project is already on this computer:");
			return offerReplace
				? LocalizationManager.GetString("ExistingCopyChoiceDialog.SeveralCopiesOpenOrReplace",
					"This project is already on this computer, in more than one place. Choose the copy to open or replace:")
				: LocalizationManager.GetString("ExistingCopyChoiceDialog.SeveralCopies",
					"This project is already on this computer, in more than one place. Choose the copy to open:");
		}

		private static string OlderCopiesPrompt(bool severalCopies, bool offerReplace)
		{
			if (!severalCopies)
				return LocalizationManager.GetString("ExistingCopyChoiceDialog.OneOlderCopy",
					"This computer has a copy of this project from before it was reset on the server. That copy can no longer Send/Receive with it:");
			return offerReplace
				? LocalizationManager.GetString("ExistingCopyChoiceDialog.SeveralOlderCopiesReplace",
					"This computer has copies of this project from before it was reset on the server. They can no longer Send/Receive with it. Choose the copy to replace:")
				: LocalizationManager.GetString("ExistingCopyChoiceDialog.SeveralOlderCopies",
					"This computer has copies of this project from before it was reset on the server. They can no longer Send/Receive with it:");
		}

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
				if (_openCopyButton != null && _openCopyButton.Checked)
					return ExistingCopyChoice.OpenExistingCopy;
				if (_replaceCopyButton != null && _replaceCopyButton.Checked)
					return ExistingCopyChoice.ReplaceExistingCopy;
				return _withoutSendReceiveBox.Checked
					? ExistingCopyChoice.MakeSeparateCopyWithoutSendReceive
					: ExistingCopyChoice.MakeSeparateCopy;
			}
		}

		/// <summary>
		/// The full path of the copy chosen in the list, which <see cref="ExistingCopyChoice.OpenExistingCopy"/>
		/// opens and <see cref="ExistingCopyChoice.ReplaceExistingCopy"/> replaces.
		/// </summary>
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

		private static RadioButton AddChoice(TableLayoutPanel layout, string choice, string detail, out Label detailLabel)
		{
			var button = new RadioButton { Text = choice, AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
			layout.Controls.Add(button);
			detailLabel = DetailLabel(detail, 20);
			layout.Controls.Add(detailLabel);
			return button;
		}

		private static Label DetailLabel(string detail, int indent)
		{
			return new Label
			{
				Text = detail,
				AutoSize = true,
				MaximumSize = new Size(480 - indent, 0),
				ForeColor = SystemColors.GrayText,
				Margin = new Padding(indent, 0, 0, 4)
			};
		}
	}
}
