using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Windows.Foundation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Popups;
using Windows.UI.Xaml.Navigation;
using System.Xml;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Xml.Linq;
using System.Diagnostics;
using Windows.Storage;
using Windows.Networking.BackgroundTransfer;
using Windows.Storage.Pickers;
using Windows.UI.ViewManagement;
using Windows.Web.Syndication;
using Windows.UI.Xaml.Documents;
using TagLibUWP;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Media.Animation;
using Windows.Media.Core;
using Windows.Storage.AccessCache;

namespace PodBlaster
{
    public sealed partial class MainPage : Page
    {
        public ObservableCollection<Podcast> podcasts { get; private set; }
        public ObservableCollection<Podcast_Episode> episodes { get; private set; }

        int currentlyDownloading = 0;

        StorageFolder playerTargetFolder;


        

        public MainPage()
        {
            this.InitializeComponent();

            DragEventHandler OnDropEvent = new DragEventHandler(PodList_Drop);

            PodList.AddHandler(Control.DropEvent, OnDropEvent , true);

            StatusCommand.Text = "No Active Downloads";

            ApplicationView.PreferredLaunchViewSize = new Size(320, 1000);
            ApplicationView.PreferredLaunchWindowingMode = ApplicationViewWindowingMode.PreferredLaunchViewSize;

            podcasts = new ObservableCollection<Podcast>();

        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            await OOBE();

            Write_No_Downloaded_Eps();

            StorageFolder PodBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync("Podblaster");

            await Show_Downloaded_Episodes(PodBlasterFolder);

            StorageFile XMLFile = await PodBlasterFolder.GetFileAsync("stations.xml");
            Stream XMLContent = await XMLFile.OpenStreamForReadAsync();

            string XMLOutput;

            using (StreamReader sr = new StreamReader(XMLContent))
            {
                XMLOutput = await sr.ReadToEndAsync();
            }

            XDocument stationsXML = XDocument.Parse(XMLOutput);
                


            var podData = from query in stationsXML.Descendants("station")
                          select new Podcast
                          {
                              stationName = (string)query.Element("stationName"),
                              stationURL = (string)query.Element("stationURL")
                              
                          };

            foreach (var n in podData)
            {
                PodList.Items.Add(n);
            }
        }

        private async Task OOBE()
        {
            // If you haven't used the application before, this will bootstrap you with a sample XML file
            // and create the root folder and download subfolder.

            // Let's look for the folders...

            try {
                StorageFolder podBlasterParent = await KnownFolders.MusicLibrary.GetFolderAsync(@"PodBlaster");
                StorageFolder podBlasterDownloads = await KnownFolders.MusicLibrary.GetFolderAsync(@"PodBlaster\Downloads");
            } catch
            {
                StorageFolder musicLibrary = await KnownFolders.MusicLibrary.CreateFolderAsync(@"PodBlaster");
                StorageFolder musicLibraryDownloads = await musicLibrary.CreateFolderAsync(@"Downloads");

            }

            // Let's look for an XML file...

            try
            {
                StorageFolder podBlasterParent =  await KnownFolders.MusicLibrary.GetFolderAsync(@"PodBlaster");
                StorageFile podBlasterXML = await podBlasterParent.GetFileAsync(@"stations.xml");
            } catch {
                StorageFolder podBlasterParent = await KnownFolders.MusicLibrary.GetFolderAsync(@"PodBlaster");

                XmlDocument outputXML = new XmlDocument();


                XmlElement rootElement = outputXML.CreateElement(string.Empty, "stations", string.Empty);
                outputXML.AppendChild(rootElement);

                XmlSignificantWhitespace sigws = outputXML.CreateSignificantWhitespace("\n\t");
                rootElement.InsertAfter(sigws, rootElement.FirstChild);

                List<Podcast> starterList = new List<Podcast>();
                Podcast replyAll = new Podcast();
                replyAll.stationName = "Reply All";
                replyAll.stationURL = "https://feeds.gimletmedia.com/hearreplyall";

                starterList.Add(replyAll);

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
                
                StorageFile XMLFile = await podBlasterParent.CreateFileAsync("stations.xml");
                await FileIO.WriteTextAsync(XMLFile, outputXML.InnerXml.ToString());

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

            if (episodesDownloaded.Count == 0) { Write_No_Downloaded_Eps(); }
            
        }

        private async void PodList_ItemClick(object sender, ItemClickEventArgs e)
        {
            
            Windows.Web.Syndication.SyndicationClient client = new Windows.Web.Syndication.SyndicationClient();
            Windows.Web.Syndication.SyndicationFeed feed;

            Podcast poddy = e.ClickedItem as Podcast;

            string feedName = poddy.stationURL;

            Uri rssFeed = new Uri(feedName);
            try
            {
                feed = await client.RetrieveFeedAsync(rssFeed);

                PushFeedToDetails(feed);
            } catch
            {
                await Show_Error_Dialog("There's a problem downloading that feed. " +
                    "If you're connected to the Internet, double-check the RSS URL.");

            }
        }



        private void PushFeedToDetails(SyndicationFeed feed)
        {

            Background_Episodes_Image.Opacity = 0;

            Uri getImageFromFeed = feed.ImageUri;

            try { 

            var bgimage = new BitmapImage(getImageFromFeed);
  
            Background_Episodes_Image.Source = bgimage;
                Podcast_PosterImage.Source = bgimage;

                SolidColorBrush blackBrush = new SolidColorBrush(Windows.UI.Colors.Black);
                
                PosterBorder.BorderBrush = blackBrush;
            } catch (Exception e)
            {
                Background_Episodes_Image.Source = null;
                Podcast_PosterImage.Source = null;
                SolidColorBrush whiteBrush= new SolidColorBrush(Windows.UI.Colors.White);

                PosterBorder.BorderBrush = whiteBrush;
            }

            episodes = new ObservableCollection<Podcast_Episode>();

            int NumberOfEpisodes = feed.Items.Count;

            PodcastHeader.Text = feed.Title.Text;

            Episode_List.Items.Clear();
            
            
            for (int i = 0; i < (NumberOfEpisodes); i++)
            {
                SyndicationItem item = feed.Items[i];
                SyndicationLink link = feed.Links[0];
                //  Debug.WriteLine(item.Summary.Text);
                //  Debug.WriteLine(item.PublishedDate.ToString());

                TextBlock TextBox = new TextBlock();
                TextBox.TextWrapping = TextWrapping.Wrap;

                string formattedDate = item.PublishedDate.ToLocalTime().ToString("yyyy-MM-dd");
                TextBox.Text = formattedDate + ": " + item.Title.Text;
                    
                    
                //Uri currentAddUri = new Uri(item.ItemUri.AbsoluteUri);
                // currentUris.Add(currentAddUri);



                if (item.Links.Count > 0)
                {
                    Hyperlink hyperlink = new Hyperlink();

                    Windows.Web.Syndication.SyndicationLink rssLink = item.Links.Last();

                    string rssLinkToUse = String.Format("{0}://{1}{2}",
                        rssLink.Uri.Scheme, rssLink.Uri.Authority, rssLink.Uri.AbsolutePath);

                    hyperlink.NavigateUri = new Uri(rssLinkToUse);
                    TextBox.Inlines.Add(hyperlink);
                }

                Episode_List.Items.Add(TextBox);

            }



        }

        

        private async Task HttpDownloadAsync(string stationURL, string episodeNameString, string showName)
        {
            Uri uri = new Uri(stationURL);

            StorageFolder PodBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"PodBlaster\Downloads");

            StorageFile destinationFile = await PodBlasterFolder.CreateFileAsync(
                "_temp_" + System.IO.Path.GetFileName(uri.ToString()), CreationCollisionOption.ReplaceExisting);

            BackgroundDownloader downloader = new BackgroundDownloader();
            DownloadOperation download = downloader.CreateDownload(uri, destinationFile);

            await Add_Another_Download(System.IO.Path.GetFileName(uri.ToString()));

            await download.StartAsync();

            await CompleteDownloading(System.IO.Path.GetFileName(uri.ToString()));

            showName = showName.Replace("'", "");
            showName = showName.Replace(":", " - ");
            episodeNameString = episodeNameString.Replace("'", "");
            episodeNameString = episodeNameString.Replace(":", " - ");

            try
            {
                await destinationFile.RenameAsync(showName + " - " + episodeNameString + ".mp3", NameCollisionOption.ReplaceExisting);
            }
            catch (Exception)
            {
                // File rename failed - file may still be accessible with temp name
            }

            await FixUp_ID3_Tags(destinationFile, showName, episodeNameString);

            await Show_Downloaded_Episodes(PodBlasterFolder);
        }



        private async Task CompleteDownloading(string fileNameDownloading)
        {
            currentlyDownloading--;
            if (currentlyDownloading == 0)
            {
                StatusCommand.Text = "All downloads complete.";
                ProgressUnderway.Visibility = Visibility.Collapsed;
            } else {
                ProgressUnderway.Visibility = Visibility.Visible;
                if (currentlyDownloading == 1) { 
                StatusCommand.Text = currentlyDownloading + " file currently downloading. ";
                } else
                {
                    StatusCommand.Text = currentlyDownloading + " files currently downloading. ";
                }
                //Now downloading " + fileNameDownloading + "...";
            }
        }

        private async Task Add_Another_Download(string fileNameDownloading)
        {
            currentlyDownloading++;
            ProgressUnderway.Visibility = Visibility.Visible;
            if (currentlyDownloading == 1)
            {
                StatusCommand.Text = currentlyDownloading + " file currently downloading. ";
            }
            else
            {
                StatusCommand.Text = currentlyDownloading + " files currently downloading. ";
            }
            //Now downloading " + fileNameDownloading + "...";


            //BackgroundDownloader downloadingInfo = new BackgroundDownloader();

            //await BackgroundDownloader.GetCurrentDownloadsAsync();
        }

        private async Task FixUp_ID3_Tags(StorageFile destinationFile, string showName, string episodeNameString)
        {
            var gimmeTheDebug = await Task.Run(() => TagManager.ReadFile(destinationFile));
            var tag = gimmeTheDebug.Tag;

            tag.Title = episodeNameString;
            tag.Album = showName;

            await Task.Run(() => TagManager.WriteFile(destinationFile, tag));
        }

        private async void Copy_Files_to_MP3(object sender, RoutedEventArgs e)
        {

            
            FolderPicker picker = new FolderPicker();

            picker.ViewMode = PickerViewMode.List;

            picker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
            
            
            picker.FileTypeFilter.Add("*");
            StorageFolder podcastFolder = await picker.PickSingleFolderAsync();

            if (podcastFolder == null)
            {
                return;
            }

            StorageApplicationPermissions.MostRecentlyUsedList.Add(podcastFolder, "recentPodBlastFolder");
            StorageApplicationPermissions.FutureAccessList.Add(podcastFolder);

            StorageFolder PodBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
            IReadOnlyList<StorageFile> fileListToCopy = await PodBlasterFolder.GetFilesAsync();

            ProgressUnderway.Visibility = Visibility.Visible;
            StatusCommand.Text = "File copy started. Don't disconnect your player!";

            foreach (var file in fileListToCopy)
            {
                StorageFile destinationFile = await podcastFolder.CreateFileAsync(file.Name, CreationCollisionOption.ReplaceExisting);
                await file.CopyAndReplaceAsync(destinationFile);
            }

            StatusCommand.Text = "Podcasts copied. You may now disconnect";
            ProgressUnderway.Visibility = Visibility.Collapsed;
        }


        private async void Clear_Cache_Button_Click(object sender, RoutedEventArgs e)
        {
            StorageFolder PodBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
            IReadOnlyList<StorageFile> fileListToDelete = await PodBlasterFolder.GetFilesAsync();

            foreach (var file in fileListToDelete)
            {
                await file.DeleteAsync();
            }

            await Show_Downloaded_Episodes(PodBlasterFolder);
        }

        private async void Choose_Player_Folder(object sender, RoutedEventArgs e)
        {
            FolderPicker picker = new FolderPicker();
            picker.ViewMode = PickerViewMode.List;
            picker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
            picker.FileTypeFilter.Add("*");

            playerTargetFolder = await picker.PickSingleFolderAsync();

            if (playerTargetFolder != null)
            {
                StorageApplicationPermissions.FutureAccessList.Add(playerTargetFolder);
            }
        }

        private async void Episode_List_ItemClick(object sender, ItemClickEventArgs e)
        {
            TextBlock selectedTextBlock = e.ClickedItem as TextBlock;
            if (selectedTextBlock == null || selectedTextBlock.Inlines.Count < 2)
            {
                return;
            }

            Inline thisLink = selectedTextBlock.Inlines.ElementAt(1);
            Hyperlink thisLinkURL = thisLink as Hyperlink;
            if (thisLinkURL?.NavigateUri == null)
            {
                return;
            }

            string nameOfShow = selectedTextBlock.Text;

            foreach (var c in Path.GetInvalidFileNameChars()) { nameOfShow = nameOfShow.Replace(c, '-'); }
            nameOfShow = nameOfShow.Replace("'", " ");
            nameOfShow = nameOfShow.Replace(":", " - ");

            await HttpDownloadAsync(thisLinkURL.NavigateUri.ToString(), nameOfShow, PodcastHeader.Text);
        }

        private void Background_Episodes_Image_ImageOpened(object sender, RoutedEventArgs e)
        {
            var opacityAnimation = new DoubleAnimation
            {
                To = .1,
                Duration = TimeSpan.FromSeconds(1)
            };

            Storyboard.SetTarget(opacityAnimation, (DependencyObject)sender);
            Storyboard.SetTargetProperty(opacityAnimation, "Background_Episodes_Image.Opacity");

            var storyboard = new Storyboard();
            storyboard.Children.Add(opacityAnimation);
            storyboard.Begin();

        }

        private async void Downloaded_Episodes_ItemClick(object sender, ItemClickEventArgs e)
        {
            TextBlock selectedLocalEpisode = e.ClickedItem as TextBlock;
            if (selectedLocalEpisode == null)
            {
                return;
            }

            string playFileName = selectedLocalEpisode.Text;

            StorageFolder PodBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
            StorageFile playFile = await PodBlasterFolder.GetFileAsync(playFileName);

            MediaSource playSource = MediaSource.CreateFromStorageFile(playFile);
            Podcast_Player_Element.Source = playSource;
        }

        private async void Downloaded_Episodes_ButtonClick(object sender, SelectionChangedEventArgs e)
        {
            ListViewItem selectedListItem = Downloaded_Episodes.SelectedItem as ListViewItem;
            if (selectedListItem?.Content == null)
            {
                return;
            }

            string playFileName = selectedListItem.Content.ToString();

            StorageFolder PodBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
            StorageFile playFile = await PodBlasterFolder.GetFileAsync(playFileName);

            MediaSource playSource = MediaSource.CreateFromStorageFile(playFile);
            Podcast_Player_Element.Source = playSource;
        }

        private void Write_No_Downloaded_Eps()
        {
            TextBlock textBlock = new TextBlock();
            textBlock.Text = "No Currently Downloaded Episodes";
            Downloaded_Episodes.Items.Add(textBlock);
        }

        private async void Add_New_Show(object sender, RoutedEventArgs e)
        {
            AddNewShow newShow = new AddNewShow();
            ContentDialogResult addNewResult = await newShow.ShowAsync();

            if (addNewResult != ContentDialogResult.Primary)
            {
                return;
            }

            Windows.Storage.ApplicationDataContainer roamingSettings = Windows.Storage.ApplicationData.Current.RoamingSettings;

            var feedName = roamingSettings.Values["newFeedName"];
            var rssUrl = roamingSettings.Values["newRSSName"];

            if (feedName == null || rssUrl == null)
            {
                return;
            }

            Podcast createPodcast = new Podcast();
            createPodcast.stationName = feedName.ToString();
            createPodcast.stationURL = rssUrl.ToString();

            PodList.Items.Add(createPodcast);

            await Dump_Out_XML();
        }

        private async Task Dump_Out_XML()
        {
            XmlDocument outputXML = new XmlDocument();
            

            XmlElement rootElement = outputXML.CreateElement(string.Empty, "stations", string.Empty);
            outputXML.AppendChild(rootElement);
            
            XmlSignificantWhitespace sigws = outputXML.CreateSignificantWhitespace("\n\t");
            rootElement.InsertAfter(sigws, rootElement.FirstChild);

            foreach (Podcast thisOne in PodList.Items) 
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

            StorageFolder PodBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync("Podblaster");
            StorageFile XMLFile = await PodBlasterFolder.GetFileAsync("stations.xml");
            await FileIO.WriteTextAsync(XMLFile, outputXML.InnerXml.ToString());
        }

        private async void DebugMe_Click(object sender, RoutedEventArgs e)
        {
            await Dump_Out_XML();
        }

        private async void Delete_Show(object sender, RoutedEventArgs e)
        {
            var item = sender as MenuFlyoutItem;
            if (item == null)
            {
                return;
            }

            var listItem = item.DataContext as Podcast;
            if (listItem == null)
            {
                return;
            }

            PodList.Items.Remove(listItem);
            Clear_Middle();

            await Dump_Out_XML();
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
            PodcastHeader.Text = "";
            Background_Episodes_Image.Source = null;
        }

        private async void Delete_Episode(object sender, RoutedEventArgs e)
        {
            var item = sender as MenuFlyoutItem;
            if (item?.DataContext == null)
            {
                return;
            }

            var listItem = item.DataContext.ToString();

            StorageFolder PodBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
            StorageFile fileToDelete = await PodBlasterFolder.GetFileAsync(listItem);

            await fileToDelete.DeleteAsync();
            await Show_Downloaded_Episodes(PodBlasterFolder);
        }

        private async void Copy_Single_File_to_MP3(object sender, RoutedEventArgs e)
        {
            var item = sender as MenuFlyoutItem;
            if (item?.DataContext == null)
            {
                return;
            }

            var listItem = item.DataContext.ToString();

            StorageFolder PodBlasterFolder = await KnownFolders.MusicLibrary.GetFolderAsync(@"Podblaster\Downloads");
            StorageFile fileToCopy = await PodBlasterFolder.GetFileAsync(listItem);

            FolderPicker picker = new FolderPicker();
            picker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
            picker.FileTypeFilter.Add("*");

            StorageFolder podcastFolder = await picker.PickSingleFolderAsync();
            if (podcastFolder == null)
            {
                return;
            }

            StatusCommand.Text = "File copy started. Don't disconnect your player!";

            StorageFile destinationFile = await podcastFolder.CreateFileAsync(fileToCopy.Name, CreationCollisionOption.ReplaceExisting);
            await fileToCopy.CopyAndReplaceAsync(destinationFile);

            StatusCommand.Text = "Podcast copied. You may now disconnect";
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

            var messageDialog = new MessageDialog(errorMessage);
            messageDialog.Commands.Add(new UICommand("Close"));
            messageDialog.DefaultCommandIndex = 0;
            messageDialog.CancelCommandIndex = 0;

            await messageDialog.ShowAsync();
        }

        private void Edit_Show(object sender, RoutedEventArgs e)
        {

        }
    }
}
