using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PodBlaster;

public sealed partial class DevicePickerDialog : ContentDialog
{
    public PortableDevice? SelectedDevice { get; private set; }
    public StorageFolder? SelectedFolder { get; private set; }
    public string? SelectedFolderPath { get; private set; } // Relative path for re-navigation
    public bool UseFolderPicker { get; private set; }

    private List<PortableDevice> _devices = new();
    private StorageFolder? _deviceRoot;
    private StorageFolder? _currentFolder;
    private Stack<StorageFolder> _folderHistory = new();

    public DevicePickerDialog()
    {
        this.InitializeComponent();
    }

    private async void ContentDialog_Loaded(object sender, RoutedEventArgs e)
    {
        await LoadDevicesAsync();
    }

    private async Task LoadDevicesAsync()
    {
        LoadingPanel.Visibility = Visibility.Visible;
        DeviceListView.Visibility = Visibility.Collapsed;
        NoDevicesPanel.Visibility = Visibility.Collapsed;
        IsPrimaryButtonEnabled = false;

        _devices = await PortableDeviceHelper.GetPortableDevicesAsync();

        LoadingPanel.Visibility = Visibility.Collapsed;

        if (_devices.Count > 0)
        {
            DeviceListView.ItemsSource = _devices;
            DeviceListView.Visibility = Visibility.Visible;
            DeviceListView.SelectedIndex = 0;
        }
        else
        {
            NoDevicesPanel.Visibility = Visibility.Visible;
            IsPrimaryButtonEnabled = false;
        }
    }

    private async void DeviceListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeviceListView.SelectedItem is PortableDevice device)
        {
            SelectedDevice = device;

            // Try to get the device root
            _deviceRoot = await PortableDeviceHelper.GetDeviceStorageAsync(device);

            if (_deviceRoot != null)
            {
                // Show folder selection panel
                DeviceSelectionPanel.Visibility = Visibility.Collapsed;
                FolderSelectionPanel.Visibility = Visibility.Visible;
                DeviceNameText.Text = device.Name;

                _currentFolder = _deviceRoot;
                _folderHistory.Clear();
                await LoadFoldersAsync();

                IsPrimaryButtonEnabled = true;
            }
            else
            {
                // Device access failed - suggest using Browse Folder
                await ShowErrorAsync(
                    $"Could not access {device.Name} directly.\n\n" +
                    "Try using 'Browse Folder...' instead - your device may appear as a drive in File Explorer.");
            }
        }
    }

    private async Task LoadFoldersAsync()
    {
        if (_currentFolder == null) return;

        try
        {
            // Update path display
            string path = _currentFolder.Path;
            if (_deviceRoot != null && path.StartsWith(_deviceRoot.Path))
            {
                path = path.Substring(_deviceRoot.Path.Length);
                if (string.IsNullOrEmpty(path)) path = "/";
                else path = "/" + path.Replace("\\", "/").TrimStart('/');
            }
            CurrentPathText.Text = path;

            // Load subfolders
            var folders = await _currentFolder.GetFoldersAsync();
            FolderListView.ItemsSource = folders.OrderBy(f => f.Name).ToList();

            // Update parent button state
            ParentFolderButton.IsEnabled = _folderHistory.Count > 0;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error loading folders: {ex.Message}");
            FolderListView.ItemsSource = null;
        }
    }

    private async void FolderListView_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (FolderListView.SelectedItem is StorageFolder folder)
        {
            _folderHistory.Push(_currentFolder!);
            _currentFolder = folder;
            await LoadFoldersAsync();
        }
    }

    private async void ParentFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_folderHistory.Count > 0)
        {
            _currentFolder = _folderHistory.Pop();
            await LoadFoldersAsync();
        }
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        // Go back to device selection
        FolderSelectionPanel.Visibility = Visibility.Collapsed;
        DeviceSelectionPanel.Visibility = Visibility.Visible;
        IsPrimaryButtonEnabled = false;
        SelectedDevice = null;
        _deviceRoot = null;
        _currentFolder = null;
        _folderHistory.Clear();
    }

    private async void NewFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentFolder == null) return;

        var dialog = new ContentDialog
        {
            Title = "New Folder",
            PrimaryButtonText = "Create",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot
        };

        var textBox = new TextBox
        {
            PlaceholderText = "Folder name",
            Text = "Podcasts"
        };
        dialog.Content = textBox;

        var result = await dialog.ShowAsync();

        if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(textBox.Text))
        {
            try
            {
                var newFolder = await _currentFolder.CreateFolderAsync(
                    textBox.Text.Trim(),
                    CreationCollisionOption.OpenIfExists);

                // Navigate into the new folder
                _folderHistory.Push(_currentFolder);
                _currentFolder = newFolder;
                await LoadFoldersAsync();
            }
            catch (Exception ex)
            {
                await ShowErrorAsync($"Could not create folder: {ex.Message}");
            }
        }
    }

    private void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Use the currently browsed folder, or selected subfolder
        if (FolderListView.SelectedItem is StorageFolder selectedSubfolder)
        {
            SelectedFolder = selectedSubfolder;
        }
        else
        {
            SelectedFolder = _currentFolder;
        }

        if (SelectedFolder == null)
        {
            args.Cancel = true;
            return;
        }

        // Store relative path for re-navigation (MTP connections go stale)
        if (_deviceRoot != null && SelectedFolder.Path.StartsWith(_deviceRoot.Path))
        {
            SelectedFolderPath = SelectedFolder.Path.Substring(_deviceRoot.Path.Length).TrimStart('\\', '/');
        }
        else
        {
            SelectedFolderPath = "";
        }
    }

    private async void ContentDialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // User wants to browse for a folder instead (regular file system)
        args.Cancel = true; // Don't close yet

        UseFolderPicker = true;

        var picker = new FolderPicker();
        picker.ViewMode = PickerViewMode.List;
        picker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
        picker.FileTypeFilter.Add("*");

        // Initialize with window handle
        var window = App.MainWindow;
        if (window != null)
        {
            var hwnd = WindowNative.GetWindowHandle(window);
            InitializeWithWindow.Initialize(picker, hwnd);
        }

        var folder = await picker.PickSingleFolderAsync();
        if (folder != null)
        {
            SelectedFolder = folder;
            Hide(); // Close the dialog with success
        }
    }

    private async Task ShowErrorAsync(string message)
    {
        var errorDialog = new ContentDialog
        {
            Title = "Error",
            Content = message,
            CloseButtonText = "OK",
            XamlRoot = this.XamlRoot
        };
        await errorDialog.ShowAsync();
    }
}
