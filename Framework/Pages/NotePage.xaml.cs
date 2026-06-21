using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NoteTask.Utils;
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace NoteTask
{
    /// <summary>
    /// Page that hosts the note editor UI and coordinates loading, saving, and deleting notes.
    /// Notes are stored as JSON files in the app's local folder and edited with an RTF-capable RichEditBox.
    /// The page exposes bindable properties to reflect editor state (unsaved changes and whether the note is an existing file).
    /// </summary>
    public sealed partial class NotePage : Page, INotifyPropertyChanged
    {
        // Default indent amount used when toggling bulleted lists.
        private const float indentAmount = 24.0f;

        // Tracks whether the currently displayed editor content differs from the last saved content.
        private bool _isDirty = false;

        /// <summary>
        /// True when the editor content has unsaved changes relative to the persisted note.
        /// Bound to UI to show unsaved state.
        /// </summary>
        public bool IsDirty
        {
            get => _isDirty;
            set
            {
                if (_isDirty == value)
                    return;

                _isDirty = value;
                OnPropertyChanged();
            }
        }

        // Tracks whether the editor currently represents a note that was loaded from disk.
        private bool _isEditingExistingNote = false;

        /// <summary>
        /// True when the editor is displaying a note that was loaded from a file.
        /// Used to show or hide UI elements that only apply to existing notes.
        /// </summary>
        public bool IsEditingExistingNote
        {
            get => _isEditingExistingNote;
            set
            {
                if (_isEditingExistingNote == value)
                    return;

                _isEditingExistingNote = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// Standard INotifyPropertyChanged event used by bindings on this page.
        /// </summary>
        public event PropertyChangedEventHandler? PropertyChanged;

        // App local folder where note JSON files are stored and enumerated.
        private StorageFolder storageFolder = ApplicationData.Current.LocalFolder;

        // The NoteFile model currently loaded into the editor (null when creating a new note).
        private NoteFile? NoteFile = null;

        // Flag used to ignore the first TextChanged event that occurs while programmatically loading content.
        private bool isLoading = false;
        private bool forceDirty = false;

        /// <summary>
        /// Initializes the page and hooks the Loaded event to refresh the notes list when visible.
        /// </summary>
        public NotePage()
        {
            InitializeComponent();
            Loaded += NotePage_Loaded;
        }

        /// <summary>
        /// Invoked when the page is loaded/visible; refreshes the list of saved notes from disk.
        /// </summary>
        private async void NotePage_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshTasksList();
        }

        /// <summary>
        /// Handler for the Save button. Persists the current editor contents to "{title}.json".
        /// If the title is empty DocumentUtils.SaveNoteFile will determine behavior.
        /// </summary>
        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            SaveEntry();
        }

        private async void LoadButton_Click(object sender, RoutedEventArgs e)
        {
            var folderPicker = new FolderPicker();
            folderPicker.FileTypeFilter.Add("*");
            folderPicker.SuggestedStartLocation = PickerLocationId.ComputerFolder;

            var hWindow = WindowNative.GetWindowHandle(this);
            InitializeWithWindow.Initialize(folderPicker, hWindow);

            var selectedFolder = await folderPicker.PickSingleFolderAsync();
            if (selectedFolder != null)
            {
                storageFolder = selectedFolder;
            }
            else
            {
                storageFolder = ApplicationData.Current.LocalFolder;
            }


            RefreshTasksList();
        }

        /// <summary>
        /// Handler for the New button. If there are unsaved changes the current note is saved,
        /// then the editor is cleared to create a new note.
        /// </summary>
        private async void NewButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsDirty)
            {
                SaveEntry();
            }

            ClearDocument();
        }

        /// <summary>
        /// Handler for the Delete button. Deletes the selected file from the list if present,
        /// otherwise attempts to locate and delete the file matching the current title.
        /// After deletion the editor is cleared and the file list refreshed.
        /// </summary>
        private async void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            var selectedItem = NoteList.SelectedItem;
            if (selectedItem != null)
            {
                await DocumentUtils.DeleteFile((StorageFile)selectedItem);
            }
            else
            {
                if (NoteFile == null || string.IsNullOrEmpty(NoteFile.FileTitle))
                    return;

                var foundFile = await DocumentUtils.FindNoteFile(FileTitle.Text, storageFolder);
                if (foundFile == null)
                    return;

                await DocumentUtils.DeleteFile(foundFile);
            }

            ClearDocument();
            RefreshTasksList();
        }

        /// <summary>
        /// SelectionChanged handler for the notes ListBox. Loads the selected file's contents
        /// into the editor and updates internal state to reflect that the editor matches disk.
        /// </summary>
        private async void Task_Selected(object sender, SelectionChangedEventArgs e)
        {
            NoteFile = null;
            var selectedItem = NoteList.SelectedItem;

            if (selectedItem == null)
                return;

            var selection = (StorageFile)selectedItem;
            if (selection == null)
                return;

            NoteFile = await DocumentUtils.LoadNoteFile(selection);
            if (NoteFile == null)
                return;

            // After loading we consider the editor to match saved content.
            IsDirty = false;

            // suppress the immediate TextChanged event caused by SetText
            isLoading = true;
            IsEditingExistingNote = true;

            RepaintAppElements();
        }

        /// <summary>
        /// TextChanged handler for the RichEditBox. Updates the IsDirty property based on current text.
        /// </summary>
        private void NoteEditor_TextChanged(object sender, RoutedEventArgs e)
        {
            GetIsDirty();
        }

        /// <summary>
        /// Toggles a bulleted list on the current paragraph selection and updates indents.
        /// Marks the document as changed.
        /// </summary>
        private void ToggleBullets_Click(object sender, RoutedEventArgs e)
        {
            var format = NoteEditor.Document.Selection.ParagraphFormat;
            if (format.ListType == Microsoft.UI.Text.MarkerType.Bullet)
            {
                format.ListType = Microsoft.UI.Text.MarkerType.None;
                format.SetIndents(0.0f, 0.0f, 0.0f);
            }
            else
            {
                format.ListType = Microsoft.UI.Text.MarkerType.Bullet;
                format.SetIndents(-indentAmount / 2, indentAmount, 0.0f);
            }

            forceDirty = true;
            GetIsDirty();
        }

        /// <summary>
        /// Toggles strikethrough on the current character selection and marks the document changed.
        /// </summary>
        private void ToggleStrikethrough_Click(object sender, RoutedEventArgs e)
        {
            var format = NoteEditor.Document.Selection.CharacterFormat;
            if (format.Strikethrough == Microsoft.UI.Text.FormatEffect.On)
            {
                format.Strikethrough = Microsoft.UI.Text.FormatEffect.Off;
            }
            else
            {
                format.Strikethrough = Microsoft.UI.Text.FormatEffect.On;
            }

            forceDirty = true;
            GetIsDirty();
        }

        /// <summary>
        /// Apply heading 1 styling to the current selection and mark document as dirty.
        /// </summary>
        private void FormatHeader1_Click(object sender, RoutedEventArgs e)
        {
            ApplyHeadingStyle(15.0f, Microsoft.UI.Text.FontWeights.Bold, 12.0f);

            forceDirty = true;
            GetIsDirty();
        }

        /// <summary>
        /// Apply heading 2 styling to the current selection and mark document as dirty.
        /// </summary>
        private void FormatHeader2_Click(object sender, RoutedEventArgs e)
        {
            ApplyHeadingStyle(13.0f, Microsoft.UI.Text.FontWeights.Bold, 8.0f);

            forceDirty = true;
            GetIsDirty();
        }

        /// <summary>
        /// Apply body text styling to the current selection and mark document as dirty.
        /// </summary>
        private void FormatBody_Click(object sender, RoutedEventArgs e)
        {
            ApplyHeadingStyle(11.0f, Microsoft.UI.Text.FontWeights.Normal, 0.0f);

            forceDirty = true;
            GetIsDirty();
        }

        /// <summary>
        /// Clears character and paragraph formatting for the current selection and marks document as dirty.
        /// </summary>
        private void ClearFormat_Click(object sender, RoutedEventArgs e)
        {
            ClearFormatting(11.0f, Microsoft.UI.Text.FontWeights.Normal, 0.0f);

            forceDirty = true;
            GetIsDirty();
        }

        #region Helper Utilities
        /// <summary>
        /// Enumerates items in the application's local folder and repopulates the ListBox of saved notes.
        /// Preserves the previously selected item when possible.
        /// </summary>
        private async void RefreshTasksList()
        {
            var selectedItem = NoteList.SelectedItem as StorageFile;
            NoteList.Items.Clear();

            var foundFiles = await storageFolder.GetItemsAsync();
            foreach (var file in foundFiles)
            {
                if (file == null)
                    continue;

                if (NoteList.Items.Contains(file))
                    continue;

                NoteList.Items.Add(file);
                if (selectedItem == null)
                    continue;

                if (file.Name == selectedItem.Name)
                {
                    NoteList.SelectedItem = file;
                    NoteList.ScrollIntoView(file);
                }
            }
        }

        /// <summary>
        /// Reads the editor RTF, cleans it, and writes or replaces a note JSON file named "{title}.json".
        /// Updates UI state to reflect the saved content.
        /// </summary>
        private async void SaveEntry()
        {
            NoteEditor.TextDocument.GetText(Microsoft.UI.Text.TextGetOptions.FormatRtf, out var content);
            content = DocumentUtils.CleanText(content);

            NoteEditor.TextDocument.GetText(Microsoft.UI.Text.TextGetOptions.None, out var hashableContent);
            await DocumentUtils.SaveNoteFile(FileTitle.Text, content, hashableContent, storageFolder, NoteFile);

            IsDirty = false;
            forceDirty = false;
            IsEditingExistingNote = true;

            RepaintAppElements();
            RefreshTasksList();
        }

        /// <summary>
        /// Writes values from the loaded NoteFile into the UI (title, created date and editor content).
        /// Updates the cached hash to reflect the loaded content.
        /// </summary>
        private void RepaintAppElements()
        {
            if (NoteFile == null)
                return;

            FileTitle.Text = NoteFile.FileTitle;
            DateCreated.Text = $"Created: {NoteFile.DateCreated}";

            if (string.IsNullOrEmpty(NoteFile.FileContent))
                return;

            var content = NoteFile.FileContent;
            NoteEditor.Document.SetText(Microsoft.UI.Text.TextSetOptions.FormatRtf, content);

            var hash = NoteFile.FileHash;

            if (string.IsNullOrEmpty(hash) == false)
            {
                CachedHash.Text = $"Hash: {NoteFile.FileHash}";
            }

            GetIsDirty();
        }

        /// <summary>
        /// Reads the current plain text from the editor, cleans it and computes a hash.
        /// Returns true if the hash matches the cached value (no change), false otherwise.
        /// Updates the cached hash when different.
        /// </summary>
        private bool GetTextCache()
        {
            NoteEditor.TextDocument.GetText(Microsoft.UI.Text.TextGetOptions.None, out var content);
            if (string.IsNullOrEmpty(content))
                return false;

            var hash = DocumentUtils.GetHash(content);
            if (string.IsNullOrEmpty(hash))
                return false;

            DetectedHash.Text = $"Detected Hash: {hash}";

            if (NoteFile?.FileHash == hash)
                return true;

            return false;
        }

        /// <summary>
        /// Resets the editor UI and internal state to prepare for composing a new note.
        /// Clears selection, cached hash and sets state to not editing an existing file.
        /// </summary>
        private void ClearDocument()
        {
            NoteFile = null;
            NoteList.SelectedItem = null;

            NoteEditor.TextDocument.SetText(Microsoft.UI.Text.TextSetOptions.None, string.Empty);
            FileTitle.Text = string.Empty;

            IsDirty = false;
            IsEditingExistingNote = false;
        }

        /// <summary>
        /// Determines whether the editor content differs from the last saved content and updates IsDirty.
        /// Respects the isLoading flag to avoid treating programmatic SetText as user edits.
        /// </summary>
        private void GetIsDirty()
        {
            if (forceDirty)
            {
                IsDirty = true;
                return;
            }

            if (isLoading)
            {
                // Ignore the first TextChanged raised while loading content programmatically.
                isLoading = false;
                IsDirty = false;
                return;
            }

            if (NoteFile == null || string.IsNullOrEmpty(NoteFile.FileContent) || GetTextCache())
            {
                IsDirty = false;
                return;
            }

            IsDirty = true;
        }

        /// <summary>
        /// Applies a neutral formatting to the current selection: font size, weight, color, normal style, no strikethrough,
        /// resets list type and indents and sets paragraph spacing.
        /// </summary>
        private void ClearFormatting(float fontSize, Windows.UI.Text.FontWeight fontWeight, float spaceBefore)
        {
            var themeColor = (Windows.UI.Color)Application.Current.Resources["TextFillColorPrimary"];
            var selection = NoteEditor.Document.Selection;

            var charFormat = selection.CharacterFormat;
            charFormat.Size = fontSize;
            charFormat.Weight = fontWeight.Weight;
            charFormat.ForegroundColor = themeColor;
            charFormat.FontStyle = Windows.UI.Text.FontStyle.Normal;
            charFormat.Strikethrough = Microsoft.UI.Text.FormatEffect.Off;
            charFormat.Name = "Segoe UI Variable Text";

            var paragraphFormat = selection.ParagraphFormat;
            paragraphFormat.SpaceBefore = spaceBefore;
            paragraphFormat.SpaceAfter = spaceBefore / 2;
            paragraphFormat.ListType = Microsoft.UI.Text.MarkerType.None;
            paragraphFormat.SetIndents(0.0f, 0.0f, 0.0f);
        }

        /// <summary>
        /// Applies heading-style character and paragraph formatting (size, weight and spacing) to the current selection.
        /// </summary>
        private void ApplyHeadingStyle(float fontSize, Windows.UI.Text.FontWeight fontWeight, float spaceBefore)
        {
            var selection = NoteEditor.Document.Selection;

            var charFormat = selection.CharacterFormat;
            charFormat.Size = fontSize;
            charFormat.Weight = fontWeight.Weight;

            var paragraphFormat = selection.ParagraphFormat;
            paragraphFormat.SpaceBefore = spaceBefore;
            paragraphFormat.SpaceAfter = spaceBefore / 2;

            selection.CharacterFormat = charFormat;
            selection.ParagraphFormat = paragraphFormat;
        }

        /// <summary>
        /// Raises PropertyChanged to notify bindings when a property value changes.
        /// </summary>
        /// <param name="name">Name of the changed property (automatically provided).</param>
        public void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            if (PropertyChanged == null)
                return;

            PropertyChanged.Invoke(this, new PropertyChangedEventArgs(name));
        }
        #endregion
    }
}