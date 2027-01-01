using System.Collections.ObjectModel;
using System.Net.Http;
using System.Xml;
using System.Xml.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Windows.Media.Core;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using Windows.Web.Syndication;
using WinRT.Interop;
using TagLib;

namespace PodBlaster;

public sealed partial class MainPage : Page
{
    public ObservableCollection<Podcast> Podcasts { get; private set; } = new();
    public ObservableCollection<Podcast_Episode> Episodes { get; private set; } = new();

    private int _currentlyDownloading = 0;

    public MainPage()
    {
        this.InitializeComponent();

        DragEventHandler onDropEvent = new DragEventHandler(PodList_Drop);
        PodList.AddHandler(Control.DropEvent, onDropEvent, true);

        StatusCommand.Text = "Ready";
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        await OOBE();
        Write_No_Downloaded_Eps();

        StorageFolder podBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync("Podblaster");
        await Show_Downloaded_Episodes(podBlasterFolder);

        StorageFile xmlFile = await podBlasterFolder.GetFileAsync("stations.xml");
        using Stream xmlContent = await xmlFile.OpenStreamForReadAsync();
        using StreamReader sr = new StreamReader(xmlContent);
        string xmlOutput = await sr.ReadToEndAsync();

        XDocument stationsXML = XDocument.Parse(xmlOutput);

        var podData = from query in stationsXML.Descendants("station")
                      select new Podcast
                      {
                          stationName = (string?)query.Element("stationName") ?? "",
                          stationURL = (string?)query.Element("stationURL") ?? ""
                      };

        foreach (var n in podData)
        {
            PodList.Items.Add(n);
        }
    }

    private async Task OOBE()
    {
        try
        {
            await KnownFolders.MusicLibrary.GetFolderAsync(@"PodBlaster");
            await KnownFolders.MusicLibrary.GetFolderAsync(@"PodBlaster\Downloads");
        }
        catch
        {
            StorageFolder musicLibrary = await KnownFolders.MusicLibrary.CreateFolderAsync(@"PodBlaster");
            await musicLibrary.CreateFolderAsync(@"Downloads");
        }

        try
        {
            StorageFolder podBlasterParent = await KnownFolders.MusicLibrary.GetFolderAsync(@"PodBlaster");
            await podBlasterParent.GetFileAsync(@"stations.xml");
        }
        catch
        {
            StorageFolder podBlasterParent = await KnownFolders.MusicLibrary.GetFolderAsync(@"PodBlaster");

            XmlDocument outputXML = new XmlDocument();
            XmlElement rootElement = outputXML.CreateElement(string.Empty, "stations", string.Empty);
            outputXML.AppendChild(rootElement);

            XmlSignificantWhitespace sigws = outputXML.CreateSignificantWhitespace("\n\t");
            rootElement.InsertAfter(sigws, rootElement.FirstChild);

            List<Podcast> starterList = new()
            {
                new Podcast { stationName = "Reply All", stationURL = "https://feeds.gimletmedia.com/hearreplyall" }
            };

            foreach (Podcast thisOne in starterList)
            {
                XmlElement stationElement = outputXML.CreateElement(string.Empty, "station", string.Empty);

                XmlElement stationNameElement = outputXML.CreateElement(string.Empty, "stationName", string.Empty);
                XmlText text1 = outputXML.CreateTextNode(thisOne.stationName);
                stationNameElement.AppendChild(text1);
                stationElement.AppendChild(stationNameElement);
                stationElement.InsertAfter(sigws, stationNameElement);

                XmlElement stationURLElement = outputXML.CreateElement(string.Empty, "stationURL", string.Empty);
                XmlText text2 = outputXML.CreateTextNode(thisOne.stationURL);
                stationURLElement.AppendChild(text2);
                stationElement.AppendChild(stationURLElement);
                stationElement.InsertAfter(sigws, stationURLElement);
                rootElement.AppendChild(stationElement);
            }

            StorageFile xmlFile = await podBlasterParent.CreateFileAsync("stations.xml");
            await FileIO.WriteTextAsync(xmlFile, outputXML.InnerXml);
        }
    }

    private async Task Show_Downloaded_Episodes(StorageFolder podBlasterFolder)
    {
        StorageFolder podBlasterDownloads = await KnownFolders.MusicLibrary.GetFolderAsync(@"PodBlaster\Downloads");
        IReadOnlyList<StorageFile> episodesDownloaded = await podBlasterDownloads.GetFilesAsync();

        Downloaded_Episodes.Items.Clear();

        foreach (var file in episodesDownloaded)
        {
            string fileName = file.Name;
            if (!fileName.StartsWith("_temp_"))
            {
                ListViewItem downloadedFile = new ListViewItem();
                downloadedFile.Content = fileName;
                Downloaded_Episodes.Items.Add(downloadedFile);
            }
        }

        if (episodesDownloaded.Count == 0)
        {
            Write_No_Downloaded_Eps();
        }
    }

    private async void PodList_ItemClick(object sender, ItemClickEventArgs e)
    {
        SyndicationClient client = new SyndicationClient();

        Podcast? podcast = e.ClickedItem as Podcast;
        if (podcast == null) return;

        string feedName = podcast.stationURL;
        Uri rssFeed = new Uri(feedName);

        try
        {
            SyndicationFeed feed = await client.RetrieveFeedAsync(rssFeed);
            PushFeedToDetails(feed);
        }
        catch
        {
            await Show_Error_Dialog("There's a problem downloading that feed. " +
                "If you're connected to the Internet, double-check the RSS URL.");
        }
    }

    private void PushFeedToDetails(SyndicationFeed feed)
    {
        Background_Episodes_Image.Opacity = 0;

        Uri? getImageFromFeed = feed.ImageUri;

        try
        {
            if (getImageFromFeed != null)
            {
                var bgimage = new BitmapImage(getImageFromFeed);
                Background_Episodes_Image.Source = bgimage;
                Podcast_PosterImage.Source = bgimage;
            }
        }
        catch
        {
            Background_Episodes_Image.Source = null;
            Podcast_PosterImage.Source = null;
        }

        int numberOfEpisodes = feed.Items.Count;
        PodcastHeader.Text = feed.Title?.Text ?? "Unknown Podcast";

        Episode_List.Items.Clear();

        for (int i = 0; i < numberOfEpisodes; i++)
        {
            SyndicationItem item = feed.Items[i];

            // Find the enclosure (actual audio file) URL
            var enclosureUrl = GetEnclosureUrl(item);
            if (enclosureUrl == null) continue; // Skip items without audio

            TextBlock textBox = new TextBlock();
            textBox.TextWrapping = TextWrapping.Wrap;

            string formattedDate = item.PublishedDate.ToLocalTime().ToString("yyyy-MM-dd");
            textBox.Text = formattedDate + ": " + item.Title?.Text;

            Hyperlink hyperlink = new Hyperlink();
            hyperlink.NavigateUri = enclosureUrl;
            textBox.Inlines.Add(hyperlink);

            Episode_List.Items.Add(textBox);
        }
    }

    private static Uri? GetEnclosureUrl(SyndicationItem item)
    {
        // Debug: log all links
        foreach (var link in item.Links)
        {
            System.Diagnostics.Debug.WriteLine($"Link: Rel={link.Relationship}, Type={link.MediaType}, Uri={link.Uri}");
        }

        // First, look for enclosure relationship (the actual audio file)
        foreach (var link in item.Links)
        {
            if (link.Relationship?.Equals("enclosure", StringComparison.OrdinalIgnoreCase) == true)
            {
                System.Diagnostics.Debug.WriteLine($"Found enclosure: {link.Uri}");
                return link.Uri;
            }
        }

        // Second, look for links with audio media type
        foreach (var link in item.Links)
        {
            if (!string.IsNullOrEmpty(link.MediaType) &&
                (link.MediaType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) ||
                 link.MediaType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase)))
            {
                System.Diagnostics.Debug.WriteLine($"Found audio type: {link.Uri}");
                return link.Uri;
            }
        }

        // Third, look for any link with a MediaType set (enclosures have this, regular links don't)
        foreach (var link in item.Links)
        {
            if (!string.IsNullOrEmpty(link.MediaType))
            {
                System.Diagnostics.Debug.WriteLine($"Found link with MediaType: {link.Uri}");
                return link.Uri;
            }
        }

        // Fourth: look for URLs ending in common audio extensions
        foreach (var link in item.Links)
        {
            var path = link.Uri?.AbsolutePath?.ToLowerInvariant() ?? "";
            if (path.EndsWith(".mp3") || path.EndsWith(".m4a") ||
                path.EndsWith(".aac") || path.EndsWith(".ogg") ||
                path.EndsWith(".wav"))
            {
                System.Diagnostics.Debug.WriteLine($"Found audio extension: {link.Uri}");
                return link.Uri;
            }
        }

        // Fallback: return last link (original behavior)
        if (item.Links.Count > 0)
        {
            System.Diagnostics.Debug.WriteLine($"Fallback to last link: {item.Links.Last().Uri}");
            return item.Links.Last().Uri;
        }

        return null;
    }

    private static readonly HttpClient _httpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10
        };

        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.Add("User-Agent", "PodBlaster/2.0 (Windows)");
        client.DefaultRequestHeaders.Add("Accept", "*/*");
        client.Timeout = TimeSpan.FromMinutes(30);

        return client;
    }

    private async Task HttpDownloadAsync(string stationURL, string episodeNameString, string showName)
    {
        Uri uri = new Uri(stationURL);
        string fileName = Path.GetFileName(uri.LocalPath);
        if (string.IsNullOrEmpty(fileName) || !fileName.Contains('.'))
            fileName = "episode.mp3";

        StorageFolder podBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"PodBlaster\Downloads");

        StorageFile destinationFile = await podBlasterFolder.CreateFileAsync(
            "_temp_" + fileName, CreationCollisionOption.ReplaceExisting);

        await Add_Another_Download(fileName);

        try
        {
            // Download using HttpClient with proper streaming
            using var response = await _httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? -1;

            using var contentStream = await response.Content.ReadAsStreamAsync();
            using var fileStream = await destinationFile.OpenStreamForWriteAsync();

            var buffer = new byte[81920]; // 80KB buffer
            long totalRead = 0;
            int bytesRead;

            while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                await fileStream.WriteAsync(buffer, 0, bytesRead);
                totalRead += bytesRead;

                // Update progress if we know the total size
                if (totalBytes > 0)
                {
                    var percent = (int)(totalRead * 100 / totalBytes);
                    StatusCommand.Text = $"Downloading... {percent}%";
                }
            }

            await fileStream.FlushAsync();
        }
        catch (Exception ex)
        {
            await CompleteDownloading(fileName);
            StatusCommand.Text = $"Download failed: {ex.Message}";
            try { await destinationFile.DeleteAsync(); } catch { }
            return;
        }

        await CompleteDownloading(fileName);

        showName = showName.Replace("'", "").Replace(":", " - ");
        episodeNameString = episodeNameString.Replace("'", "").Replace(":", " - ");

        try
        {
            await destinationFile.RenameAsync(showName + " - " + episodeNameString + ".mp3", NameCollisionOption.ReplaceExisting);
        }
        catch { }

        await FixUp_ID3_Tags(destinationFile, showName, episodeNameString);
        await Show_Downloaded_Episodes(podBlasterFolder);
    }

    private Task CompleteDownloading(string fileNameDownloading)
    {
        _currentlyDownloading--;
        if (_currentlyDownloading == 0)
        {
            StatusCommand.Text = "All downloads complete";
            ProgressUnderway.Visibility = Visibility.Collapsed;
            ProgressUnderway.IsActive = false;
        }
        else
        {
            ProgressUnderway.Visibility = Visibility.Visible;
            ProgressUnderway.IsActive = true;
            StatusCommand.Text = _currentlyDownloading == 1
                ? "1 file downloading..."
                : $"{_currentlyDownloading} files downloading...";
        }
        return Task.CompletedTask;
    }

    private Task Add_Another_Download(string fileNameDownloading)
    {
        _currentlyDownloading++;
        ProgressUnderway.Visibility = Visibility.Visible;
        ProgressUnderway.IsActive = true;
        StatusCommand.Text = _currentlyDownloading == 1
            ? "1 file downloading..."
            : $"{_currentlyDownloading} files downloading...";
        return Task.CompletedTask;
    }

    private async Task FixUp_ID3_Tags(StorageFile destinationFile, string showName, string episodeNameString)
    {
        try
        {
            // Use file path directly - works for unpackaged WinUI 3 apps
            await Task.Run(() =>
            {
                using var tagFile = TagLib.File.Create(destinationFile.Path);
                tagFile.Tag.Title = episodeNameString;
                tagFile.Tag.Album = showName;
                tagFile.Save();
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"ID3 tag error: {ex.Message}");
        }
    }

    private async void Copy_Files_to_MP3(object sender, RoutedEventArgs e)
    {
        // Show device picker dialog
        var devicePicker = new DevicePickerDialog();
        devicePicker.XamlRoot = this.XamlRoot;

        var result = await devicePicker.ShowAsync();

        StorageFolder? targetFolder = null;
        string deviceName = "device";

        PortableDevice? mtpDevice = null;
        string? mtpFolderPath = null;

        if (result == ContentDialogResult.Primary && devicePicker.SelectedFolder != null)
        {
            // User selected an MTP device - store info for refresh
            mtpDevice = devicePicker.SelectedDevice;
            mtpFolderPath = devicePicker.SelectedFolderPath;
            deviceName = mtpDevice?.Name ?? "device";

            // Get fresh folder reference right before copying
            if (mtpDevice != null)
            {
                targetFolder = await PortableDeviceHelper.RefreshDeviceFolderAsync(mtpDevice, mtpFolderPath ?? "");
            }
            else
            {
                targetFolder = devicePicker.SelectedFolder;
            }
        }
        else if (devicePicker.UseFolderPicker && devicePicker.SelectedFolder != null)
        {
            // User used folder picker
            targetFolder = devicePicker.SelectedFolder;
            deviceName = targetFolder.Name;
            StorageApplicationPermissions.FutureAccessList.Add(targetFolder);
        }
        else
        {
            return; // User cancelled
        }

        if (targetFolder == null)
        {
            StatusCommand.Text = "Could not connect to device";
            return;
        }

        StorageFolder podBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
        IReadOnlyList<StorageFile> fileListToCopy = await podBlasterFolder.GetFilesAsync();

        if (fileListToCopy.Count == 0)
        {
            StatusCommand.Text = "No files to copy";
            return;
        }

        ProgressUnderway.Visibility = Visibility.Visible;
        ProgressUnderway.IsActive = true;

        // Log target folder info for debugging
        System.Diagnostics.Debug.WriteLine($"Target folder: {targetFolder.Path}");
        System.Diagnostics.Debug.WriteLine($"Target folder name: {targetFolder.Name}");

        int copied = 0;
        int failed = 0;
        int total = fileListToCopy.Count;
        bool isMtpDevice = mtpDevice != null;

        foreach (var file in fileListToCopy)
        {
            StatusCommand.Text = $"Copying {++copied}/{total} to {deviceName}...";

            bool success = false;

            // For MTP devices, refresh folder connection before each file
            if (isMtpDevice && mtpDevice != null)
            {
                await Task.Delay(500); // Delay between MTP transfers
                var freshFolder = await PortableDeviceHelper.RefreshDeviceFolderAsync(mtpDevice, mtpFolderPath ?? "");
                if (freshFolder != null)
                {
                    targetFolder = freshFolder;
                }
            }

            // Try to copy with helper
            success = await PortableDeviceHelper.CopyFileToDeviceAsync(file, targetFolder!);

            if (!success)
            {
                failed++;
                System.Diagnostics.Debug.WriteLine($"Failed to copy: {file.Name}");

                // For MTP, wait longer before next attempt
                if (isMtpDevice)
                {
                    await Task.Delay(1000);
                }
            }
        }

        ProgressUnderway.Visibility = Visibility.Collapsed;
        ProgressUnderway.IsActive = false;

        if (failed == 0)
        {
            StatusCommand.Text = $"Copied {total} files to {deviceName}";
        }
        else if (failed == total)
        {
            StatusCommand.Text = $"Copy failed - try using Windows Explorer to copy manually";
        }
        else
        {
            StatusCommand.Text = $"Copied {total - failed}/{total} files ({failed} failed)";
        }
    }

    private async void Clear_Cache_Button_Click(object sender, RoutedEventArgs e)
    {
        StorageFolder podBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
        IReadOnlyList<StorageFile> fileListToDelete = await podBlasterFolder.GetFilesAsync();

        foreach (var file in fileListToDelete)
        {
            await file.DeleteAsync();
        }

        await Show_Downloaded_Episodes(podBlasterFolder);
        StatusCommand.Text = "Downloads cleared";
    }


    private async void Episode_List_ItemClick(object sender, ItemClickEventArgs e)
    {
        TextBlock? selectedTextBlock = e.ClickedItem as TextBlock;
        if (selectedTextBlock == null || selectedTextBlock.Inlines.Count < 2) return;

        Inline thisLink = selectedTextBlock.Inlines.ElementAt(1);
        Hyperlink? thisLinkURL = thisLink as Hyperlink;
        if (thisLinkURL?.NavigateUri == null) return;

        string nameOfShow = selectedTextBlock.Text ?? "";

        foreach (var c in Path.GetInvalidFileNameChars())
        {
            nameOfShow = nameOfShow.Replace(c, '-');
        }
        nameOfShow = nameOfShow.Replace("'", " ").Replace(":", " - ");

        await HttpDownloadAsync(thisLinkURL.NavigateUri.ToString(), nameOfShow, PodcastHeader.Text ?? "");
    }

    private void Background_Episodes_Image_ImageOpened(object sender, RoutedEventArgs e)
    {
        var opacityAnimation = new DoubleAnimation
        {
            To = 0.08,
            Duration = TimeSpan.FromMilliseconds(500)
        };

        Storyboard.SetTarget(opacityAnimation, (DependencyObject)sender);
        Storyboard.SetTargetProperty(opacityAnimation, "Opacity");

        var storyboard = new Storyboard();
        storyboard.Children.Add(opacityAnimation);
        storyboard.Begin();
    }

    private async void Downloaded_Episodes_ItemClick(object sender, ItemClickEventArgs e)
    {
        TextBlock? selectedLocalEpisode = e.ClickedItem as TextBlock;
        if (selectedLocalEpisode == null) return;

        string playFileName = selectedLocalEpisode.Text ?? "";

        StorageFolder podBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
        StorageFile playFile = await podBlasterFolder.GetFileAsync(playFileName);

        MediaSource playSource = MediaSource.CreateFromStorageFile(playFile);
        Podcast_Player_Element.Source = playSource;
    }

    private async void Downloaded_Episodes_ButtonClick(object sender, SelectionChangedEventArgs e)
    {
        ListViewItem? selectedListItem = Downloaded_Episodes.SelectedItem as ListViewItem;
        if (selectedListItem?.Content == null) return;

        string playFileName = selectedListItem.Content.ToString() ?? "";

        StorageFolder podBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
        StorageFile playFile = await podBlasterFolder.GetFileAsync(playFileName);

        MediaSource playSource = MediaSource.CreateFromStorageFile(playFile);
        Podcast_Player_Element.Source = playSource;
    }

    private void Write_No_Downloaded_Eps()
    {
        TextBlock textBlock = new TextBlock
        {
            Text = "No downloaded episodes",
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        };
        Downloaded_Episodes.Items.Add(textBlock);
    }

    private async void Add_New_Show(object sender, RoutedEventArgs e)
    {
        AddNewShow dialog = new AddNewShow();
        dialog.XamlRoot = this.XamlRoot;

        ContentDialogResult result = await dialog.ShowAsync();

        if (result != ContentDialogResult.Primary) return;

        if (string.IsNullOrEmpty(dialog.FeedName) || string.IsNullOrEmpty(dialog.RssUrl)) return;

        Podcast createPodcast = new Podcast
        {
            stationName = dialog.FeedName,
            stationURL = dialog.RssUrl
        };

        PodList.Items.Add(createPodcast);
        await Dump_Out_XML();

        StatusCommand.Text = $"Added: {createPodcast.stationName}";
    }

    private async Task Dump_Out_XML()
    {
        XmlDocument outputXML = new XmlDocument();

        XmlElement rootElement = outputXML.CreateElement(string.Empty, "stations", string.Empty);
        outputXML.AppendChild(rootElement);

        XmlSignificantWhitespace sigws = outputXML.CreateSignificantWhitespace("\n\t");
        rootElement.InsertAfter(sigws, rootElement.FirstChild);

        foreach (Podcast thisOne in PodList.Items.Cast<Podcast>())
        {
            XmlElement stationElement = outputXML.CreateElement(string.Empty, "station", string.Empty);

            XmlElement stationNameElement = outputXML.CreateElement(string.Empty, "stationName", string.Empty);
            XmlText text1 = outputXML.CreateTextNode(thisOne.stationName);
            stationNameElement.AppendChild(text1);
            stationElement.AppendChild(stationNameElement);
            stationElement.InsertAfter(sigws, stationNameElement);

            XmlElement stationURLElement = outputXML.CreateElement(string.Empty, "stationURL", string.Empty);
            XmlText text2 = outputXML.CreateTextNode(thisOne.stationURL);
            stationURLElement.AppendChild(text2);
            stationElement.AppendChild(stationURLElement);
            stationElement.InsertAfter(sigws, stationURLElement);

            rootElement.AppendChild(stationElement);
        }

        StorageFolder podBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync("Podblaster");
        StorageFile xmlFile = await podBlasterFolder.GetFileAsync("stations.xml");
        await FileIO.WriteTextAsync(xmlFile, outputXML.InnerXml);
    }

    private async void DebugMe_Click(object sender, RoutedEventArgs e)
    {
        await Dump_Out_XML();
    }

    private async void Delete_Show(object sender, RoutedEventArgs e)
    {
        var item = sender as MenuFlyoutItem;
        if (item == null) return;

        var listItem = item.DataContext as Podcast;
        if (listItem == null) return;

        PodList.Items.Remove(listItem);
        Clear_Middle();

        await Dump_Out_XML();
        StatusCommand.Text = $"Removed: {listItem.stationName}";
    }

    private void TextBlock_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        var originalSource = e.OriginalSource as FrameworkElement;
        if (originalSource != null)
        {
            DeleteShowFlyout.ShowAt(originalSource);
        }
    }

    private void Clear_Middle()
    {
        Episode_List.Items.Clear();
        PodcastHeader.Text = "Select a podcast";
        Background_Episodes_Image.Source = null;
        Podcast_PosterImage.Source = null;
    }

    private async void Delete_Episode(object sender, RoutedEventArgs e)
    {
        var item = sender as MenuFlyoutItem;
        if (item?.DataContext == null) return;

        var listItem = item.DataContext.ToString();

        StorageFolder podBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
        StorageFile fileToDelete = await podBlasterFolder.GetFileAsync(listItem ?? "");

        await fileToDelete.DeleteAsync();
        await Show_Downloaded_Episodes(podBlasterFolder);

        StatusCommand.Text = "Episode deleted";
    }

    private async void Copy_Single_File_to_MP3(object sender, RoutedEventArgs e)
    {
        var item = sender as MenuFlyoutItem;
        if (item?.DataContext == null) return;

        var listItem = item.DataContext.ToString() ?? "";

        StorageFolder podBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
        StorageFile fileToCopy = await podBlasterFolder.GetFileAsync(listItem);

        // Show device picker dialog
        var devicePicker = new DevicePickerDialog();
        devicePicker.XamlRoot = this.XamlRoot;

        var result = await devicePicker.ShowAsync();

        StorageFolder? targetFolder = null;
        string deviceName = "device";

        if (result == ContentDialogResult.Primary && devicePicker.SelectedFolder != null)
        {
            targetFolder = devicePicker.SelectedFolder;
            deviceName = devicePicker.SelectedDevice?.Name ?? "device";
        }
        else if (devicePicker.UseFolderPicker && devicePicker.SelectedFolder != null)
        {
            targetFolder = devicePicker.SelectedFolder;
            deviceName = targetFolder.Name;
        }
        else
        {
            return;
        }

        StatusCommand.Text = $"Copying to {deviceName}...";
        ProgressUnderway.Visibility = Visibility.Visible;
        ProgressUnderway.IsActive = true;

        bool success = await PortableDeviceHelper.CopyFileToDeviceAsync(fileToCopy, targetFolder);
        if (!success)
        {
            try
            {
                var destFile = await targetFolder.CreateFileAsync(fileToCopy.Name, CreationCollisionOption.ReplaceExisting);
                await fileToCopy.CopyAndReplaceAsync(destFile);
                success = true;
            }
            catch { }
        }

        ProgressUnderway.Visibility = Visibility.Collapsed;
        ProgressUnderway.IsActive = false;
        StatusCommand.Text = success ? $"Copied to {deviceName}" : "Copy failed";
    }

    private void Downloaded_Episodes_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        var originalSource = e.OriginalSource as FrameworkElement;
        if (originalSource != null)
        {
            DeleteDownloadedFlyout.ShowAt(originalSource);
        }
    }

    private async void PodList_DropCompleted(UIElement sender, DropCompletedEventArgs args)
    {
        await Dump_Out_XML();
    }

    private async void PodList_Drop(object sender, DragEventArgs e)
    {
        await Dump_Out_XML();
    }

    private async void PodList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        await Dump_Out_XML();
    }

    private void PodList_DragEnter(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move;
    }

    private async Task Show_Error_Dialog(string errorMessage)
    {
        ContentDialog dialog = new ContentDialog
        {
            Title = "Error",
            Content = errorMessage,
            CloseButtonText = "OK",
            XamlRoot = this.XamlRoot
        };

        await dialog.ShowAsync();
    }

    private void Edit_Show(object sender, RoutedEventArgs e)
    {
        // TODO: Implement edit functionality
    }

    private void InitializeWithWindow(object picker)
    {
        var window = App.MainWindow;
        if (window != null)
        {
            var hwnd = WindowNative.GetWindowHandle(window);
            InitializeWithWindow(picker, hwnd);
        }
    }

    private static void InitializeWithWindow(object obj, IntPtr hwnd)
    {
        WinRT.Interop.InitializeWithWindow.Initialize(obj, hwnd);
    }
}

