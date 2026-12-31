using Windows.Devices.Enumeration;
using Windows.Devices.Portable;
using Windows.Storage;

namespace PodBlaster;

public class PortableDevice
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DeviceInformation? DeviceInfo { get; set; }
}

public static class PortableDeviceHelper
{
    // AQS query for portable storage devices (MTP devices)
    private const string PortableDeviceSelector = "System.Devices.InterfaceClassGuid:=\"{6AC27878-A6FA-4155-BA85-F98F491D4F33}\"";

    public static async Task<List<PortableDevice>> GetPortableDevicesAsync()
    {
        var devices = new List<PortableDevice>();

        try
        {
            // Find all portable storage devices
            var deviceInfoCollection = await DeviceInformation.FindAllAsync(PortableDeviceSelector);

            foreach (var deviceInfo in deviceInfoCollection)
            {
                devices.Add(new PortableDevice
                {
                    Id = deviceInfo.Id,
                    Name = deviceInfo.Name,
                    Description = GetDeviceDescription(deviceInfo),
                    DeviceInfo = deviceInfo
                });
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error enumerating devices: {ex.Message}");
        }

        return devices;
    }

    private static string GetDeviceDescription(DeviceInformation deviceInfo)
    {
        // Try to get manufacturer or other identifying info
        if (deviceInfo.Properties.TryGetValue("System.Devices.Manufacturer", out var manufacturer))
        {
            return manufacturer?.ToString() ?? "Portable Device";
        }
        return "Portable Device";
    }

    public static Task<StorageFolder?> GetDeviceStorageAsync(PortableDevice device)
    {
        try
        {
            // Get the root storage folder for the MTP device
            var storageFolder = StorageDevice.FromId(device.Id);
            return Task.FromResult<StorageFolder?>(storageFolder);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error accessing device storage: {ex.Message}");
            return Task.FromResult<StorageFolder?>(null);
        }
    }

    public static async Task<StorageFolder?> GetOrCreateMusicFolderAsync(StorageFolder deviceRoot)
    {
        try
        {
            // Common music folder names on portable devices
            string[] musicFolderNames = { "Music", "MUSIC", "Podcasts", "PODCASTS", "Media", "MEDIA" };

            // Try to find existing music folder
            var folders = await deviceRoot.GetFoldersAsync();
            foreach (var folder in folders)
            {
                if (musicFolderNames.Contains(folder.Name, StringComparer.OrdinalIgnoreCase))
                {
                    return folder;
                }

                // Check for Garmin-specific paths
                if (folder.Name.Equals("GARMIN", StringComparison.OrdinalIgnoreCase))
                {
                    var garminFolders = await folder.GetFoldersAsync();
                    foreach (var subFolder in garminFolders)
                    {
                        if (subFolder.Name.Equals("Music", StringComparison.OrdinalIgnoreCase) ||
                            subFolder.Name.Equals("Podcasts", StringComparison.OrdinalIgnoreCase))
                        {
                            return subFolder;
                        }
                    }
                    // Create Podcasts folder in GARMIN if it doesn't exist
                    try
                    {
                        return await folder.CreateFolderAsync("Podcasts", CreationCollisionOption.OpenIfExists);
                    }
                    catch { }
                }
            }

            // Try to create a Music folder at root
            try
            {
                return await deviceRoot.CreateFolderAsync("Music", CreationCollisionOption.OpenIfExists);
            }
            catch
            {
                // If we can't create, just use root
                return deviceRoot;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error finding music folder: {ex.Message}");
            return deviceRoot;
        }
    }

    public static async Task<bool> CopyFileToDeviceAsync(StorageFile sourceFile, StorageFolder destinationFolder, IProgress<double>? progress = null)
    {
        try
        {
            // For MTP devices, we need to copy in chunks for better compatibility
            var destFile = await destinationFolder.CreateFileAsync(sourceFile.Name, CreationCollisionOption.ReplaceExisting);

            using var sourceStream = await sourceFile.OpenStreamForReadAsync();
            using var destStream = await destFile.OpenStreamForWriteAsync();

            var buffer = new byte[81920]; // 80KB buffer
            long totalBytes = sourceStream.Length;
            long bytesCopied = 0;
            int bytesRead;

            while ((bytesRead = await sourceStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                await destStream.WriteAsync(buffer, 0, bytesRead);
                bytesCopied += bytesRead;
                progress?.Report((double)bytesCopied / totalBytes * 100);
            }

            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error copying file: {ex.Message}");
            return false;
        }
    }
}
