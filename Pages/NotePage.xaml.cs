using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NoteTask.Utils;
using System;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Storage;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Linq;
using Microsoft.UI.Windowing;

namespace NoteTask
{
    /// <summary>
    /// Hosts the note editor UI and manages loading, saving and deleting notes.
    /// </summary>
    /// <remarks>
    /// Notes are serialized as JSON and stored in the application's local folder.
    /// The page exposes a title TextBox, a RichEditBox for RTF content and a ListBox
    /// showing saved files. UI state (dirty/editing) is exposed via properties used
    /// for bindings.
    /// </remarks>
    public sealed partial class NotePage : Page, INotifyPropertyChanged
    {
        // Backing field indicating the editor contains unsaved changes.
        private bool _isDirty = false;

        /// <summary>
        /// True when the current editor content differs from the last saved content.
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

        // Backing field indicating an existing note file is loaded into the editor.
        private bool _isEditingExistingNote = false;

        /// <summary>
        /// True when the editor is displaying a note that was loaded from disk.
        /// Used to toggle UI elements that are only relevant for existing notes.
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

        // Application storage folder where note files are read/written.
        private StorageFolder storageFolder = ApplicationData.Current.LocalFolder;

        // The deserialized NoteFile model currently displayed in the editor.
        private NoteFile? NoteFile = null;

        // Cached plain-text editor content used to detect changes (IsDirty).
        private string cachedText = string.Empty;

        // Internal flag used to suppress change detection while programmatically loading content.
        private bool isLoading = false;

        /// <summary>
        /// Creates the page and attaches a Loaded handler to refresh the file list.
        /// </summary>
        public NotePage()
        {
            InitializeComponent();
            Loaded += NotePage_Loaded;
        }

        /// <summary>
        /// Page Loaded event handler. Refreshes the saved notes list when the page becomes visible.
        /// </summary>
        /// <param name="sender">The page instance.</param>
        /// <param name="e">Event arguments.</param>
        private async void NotePage_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshTasksList();
        }

        /// <summary>
        /// Save button click handler. Serializes the current note and writes it to "{title}.json".
        /// No-op when the title is empty.
        /// </summary>
        /// <remarks>Async void because it's an event handler.</remarks>
        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            SaveEntry();
        }

        /// <summary>
        /// New button click handler. Saves the current note (if any) and clears the editor for a new note.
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
        /// Delete button click handler. Deletes the currently associated file from disk,
        /// clears the editor state and refreshes the file list.
        /// </summary>
        private async void DeleteButton_Click(object sender, RoutedEventArgs e)
        {
            var selectedItem = NoteList.SelectedItem;
            if (selectedItem != null)
            {
                await DeleteEntry((StorageFile)selectedItem);
            }
            else
            {
                if (NoteFile == null || string.IsNullOrEmpty(NoteFile.FileTitle))
                    return;

                var foundFile = await FindFile(NoteFile.FileTitle);
                if (foundFile == null)
                    return;

                await DeleteEntry(foundFile);
            }

            ClearDocument();
            RefreshTasksList();
        }

        /// <summary>
        /// SelectionChanged handler for the notes ListBox.
        /// Loads the selected file into the editor and updates page state.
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

            NoteFile = await LoadEntry(selection);
            if (NoteFile == null)
                return;

            // Set state after loading to reflect that the editor matches saved content.
            IsDirty = false;
            isLoading = true;
            IsEditingExistingNote = true;

            RepaintAppElements();
        }

        /// <summary>
        /// RichEditBox TextChanged handler used to update IsDirty.
        /// </summary>
        private void NoteEditor_TextChanged(object sender, RoutedEventArgs e)
        {
            CheckIsDirty();
        }

        #region Helper Utilities

        /// <summary>
        /// Reads the contents of the app local folder and repopulates the ListBox showing saved notes.
        /// Existing ListBox items are cleared first to ensure a current view.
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
                }
            }
        }

        /// <summary>
        /// Reads a JSON file and deserializes it into a NoteFile instance.
        /// </summary>
        /// <param name="file">The StorageFile to read.</param>
        /// <returns>The NoteFile or null on failure.</returns>
        private async Task<NoteFile?> LoadEntry(StorageFile file)
        {
            string json = await FileIO.ReadTextAsync(file);
            return JsonSerializer.Deserialize<NoteFile>(json);
        }

        /// <summary>
        /// Serializes the current NoteFile model and writes it to disk.
        /// If no file is associated or the title changed, a new "{title}.json" file is created/replaced.
        /// </summary>
        private async void SaveEntry()
        {
            if (string.IsNullOrEmpty(FileTitle.Text))
                return;

            NoteEditor.TextDocument.GetText(Microsoft.UI.Text.TextGetOptions.FormatRtf, out var content);
            content = CleanFile(content);

            var fileName = $"{FileTitle.Text}.json";
            var saveFile = await FindFile(fileName);

            if (NoteFile == null)
            {
                NoteFile = new NoteFile
                {
                    FileTitle = FileTitle.Text,
                    DateCreated = DateTime.Now,
                    FileContent = content
                };
            }
            else
            {
                NoteFile.FileTitle = FileTitle.Text;
                NoteFile.FileContent = content;
            }

            if (NoteFile.FileTitle != fileName || saveFile == null)
            {
                saveFile = await storageFolder.CreateFileAsync(fileName,
                                 CreationCollisionOption.ReplaceExisting);
            }

            var json = JsonSerializer.Serialize(NoteFile);
            await FileIO.WriteTextAsync(saveFile, json);

            IsDirty = false;
            IsEditingExistingNote = true;

            RepaintAppElements();
            RefreshTasksList();
        }

        private async Task DeleteEntry(StorageFile markedFile)
        {
            if (markedFile == null)
                return;

            await markedFile.DeleteAsync();
        }

        private void SetTextCache()
        {
            if (NoteFile == null)
            {
                return;
            }

            NoteEditor.TextDocument.GetText(Microsoft.UI.Text.TextGetOptions.None, out var content);
            if (string.IsNullOrEmpty(content))
            {
                return;
            }

            content = CleanFile(content);

            if (cachedText == content)
            {
                return;
            }

            cachedText = content;
        }

        private bool IsTextCached()
        {
            if (NoteFile == null)
            {
                return false;
            }

            NoteEditor.TextDocument.GetText(Microsoft.UI.Text.TextGetOptions.None, out var content);
            if (string.IsNullOrEmpty(content))
            {
                return false;
            }

            content = CleanFile(content);

            if (cachedText == content)
            {
                return true;
            }

            return false;
        }

        private async Task<StorageFile?> FindFile(string fileName)
        {
            var entry = await storageFolder.TryGetItemAsync(fileName) as StorageFile;
            return entry;
        }

        /// <summary>
        /// Copies values from the loaded NoteFile into UI elements (title, date, editor).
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

            SetTextCache();
            CheckIsDirty();
        }

        /// <summary>
        /// Clears the editor UI and resets internal state to prepare for a new note.
        /// </summary>
        private void ClearDocument()
        {
            NoteFile = null;
            NoteList.SelectedItem = null;

            cachedText = string.Empty;

            NoteEditor.TextDocument.SetText(Microsoft.UI.Text.TextSetOptions.None, string.Empty);
            FileTitle.Text = string.Empty;

            IsDirty = false;
            IsEditingExistingNote = false;
        }

        /// <summary>
        /// Cleans RTF content before saving: trims trailing CR/LF and common trailing RTF controls
        /// that represent empty paragraphs or line breaks immediately before the final brace.
        /// </summary>
        private string CleanFile(string entry)
        {
            if (string.IsNullOrEmpty(entry))
                return entry;

            entry = entry.TrimEnd('\r', '\n');

            if (entry.StartsWith("{\\rtf", StringComparison.OrdinalIgnoreCase))
            {
                var lastBrace = entry.LastIndexOf('}');

                if (lastBrace <= 0)
                    return entry;

                var i = lastBrace - 1;

                while (i >= 0)
                {
                    if (char.IsWhiteSpace(entry[i]))
                    {
                        i--;
                        continue;
                    }

                    var removed = false;

                    if (i >= 3 && entry[i - 3] == '\\'
                        && entry.Substring(i - 3, 4).Equals("\\par", StringComparison.Ordinal))
                    {
                        i -= 4;
                        removed = true;
                    }
                    else if (i >= 4 && entry[i - 4] == '\\'
                            && entry.Substring(i - 4, 5).Equals("\\line", StringComparison.Ordinal))
                    {
                        i -= 5;
                        removed = true;
                    }
                    else if (i >= 3 && entry[i - 3] == '\\'
                            && entry.Substring(i - 3, 4).Equals("\\tab", StringComparison.Ordinal))
                    {
                        i -= 4;
                        removed = true;
                    }
                    else if (i >= 4 && entry[i - 4] == '\\'
                            && entry.Substring(i - 4, 5).Equals("\\pard", StringComparison.Ordinal))
                    {
                        i -= 5;
                        removed = true;
                    }

                    if (removed == false)
                        break;
                }

                if (i != lastBrace - 1)
                {
                    string suffix = entry.Substring(lastBrace);
                    return entry.Substring(0, i + 1) + suffix;
                }
            }

            return entry;
        }

        /// <summary>
        /// Compares the current editor text to the cached saved text to determine IsDirty.
        /// Protects against detecting changes while a document is being programmatically loaded.
        /// </summary>
        private void CheckIsDirty()
        {
            if (isLoading)
            {
                // Suppress the first change notification after a programmatic load.
                isLoading = false;
                return;
            }

            if (NoteFile == null || string.IsNullOrEmpty(NoteFile.FileContent))
            {
                IsDirty = false;
                return;
            }

            if (IsTextCached())
            {
                IsDirty = false;
                return;
            }

            IsDirty = true;
        }

        /// <summary>
        /// Raises PropertyChanged for data bindings.
        /// </summary>
        /// <param name="name">The property name (automatically provided by CallerMemberName).</param>
        public void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        #endregion
    }
}