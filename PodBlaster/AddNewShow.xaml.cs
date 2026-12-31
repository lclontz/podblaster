using Microsoft.UI.Xaml.Controls;

namespace PodBlaster;

public sealed partial class AddNewShow : ContentDialog
{
    public string FeedName { get; private set; } = string.Empty;
    public string RssUrl { get; private set; } = string.Empty;

    public AddNewShow()
    {
        this.InitializeComponent();
    }

    private void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        FeedName = NewFeedName.Text.Trim();
        RssUrl = NewRSSName.Text.Trim();

        // Validate input
        if (string.IsNullOrEmpty(FeedName) || string.IsNullOrEmpty(RssUrl))
        {
            args.Cancel = true;
        }
    }

    private void ContentDialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
    }
}
