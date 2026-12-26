using Microsoft.UI.Xaml.Controls;

namespace PodBlaster;

public sealed partial class AddNewShow : ContentDialog
{
    public AddNewShow()
    {
        this.InitializeComponent();
    }

    private void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var roamingSettings = Windows.Storage.ApplicationData.Current.RoamingSettings;
        roamingSettings.Values["newFeedName"] = NewFeedName.Text;
        roamingSettings.Values["newRSSName"] = NewRSSName.Text;
    }

    private void ContentDialog_SecondaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
    }
}
