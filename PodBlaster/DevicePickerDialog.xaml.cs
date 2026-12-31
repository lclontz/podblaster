using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PodBlaster;

public sealed partial class DevicePickerDialog : ContentDialog
{
    public PortableDevice? SelectedDevice { get; private set; }
    public StorageFolder? SelectedFolder { get; private set; }
    public bool UseFolderPicker { get; private set; }

    private List<PortableDevice> _devices = new();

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
            IsPrimaryButtonEnabled = true;
        }
        else
        {
            NoDevicesPanel.Visibility = Visibility.Visible;
            IsPrimaryButtonEnabled = false;
        }
    }

    private async void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (DeviceListView.SelectedItem is PortableDevice device)
        {
            SelectedDevice = device;

            // Try to get the storage folder for the device
            var deviceRoot = await PortableDeviceHelper.GetDeviceStorageAsync(device);
            if (deviceRoot != null)
            {
                SelectedFolder = await PortableDeviceHelper.GetOrCreateMusicFolderAsync(deviceRoot);
            }

            if (SelectedFolder == null)
            {
                args.Cancel = true;
                await ShowErrorAsync("Could not access the device. Make sure it's unlocked and try again.");
            }
        }
        else
        {
            args.Cancel = true;
        }
    }

    private async void ContentDialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // User wants to browse for a folder instead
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
