using System.Diagnostics;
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
    public StorageFolder? RootFolder { get; set; }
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
                var device = new PortableDevice
                {
                    Id = deviceInfo.Id,
                    Name = deviceInfo.Name,
                    Description = GetDeviceDescription(deviceInfo),
                    DeviceInfo = deviceInfo
                };

                // Try to get root folder immediately to verify access
                try
                {
                    device.RootFolder = StorageDevice.FromId(deviceInfo.Id);
                    System.Diagnostics.Debug.WriteLine($"Device '{device.Name}' accessible at: {device.RootFolder?.Path}");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Device '{device.Name}' - initial access failed: {ex.Message}");
                    // Still add the device, we'll try alternative methods later
                }

                devices.Add(device);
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

    public static async Task<StorageFolder?> GetDeviceStorageAsync(PortableDevice device)
    {
        // First, try cached root folder
        if (device.RootFolder != null)
        {
            try
            {
                // Verify it's still accessible
                await device.RootFolder.GetFoldersAsync();
                return device.RootFolder;
            }
            catch
            {
                device.RootFolder = null;
            }
        }

        // Try StorageDevice.FromId
        try
        {
            var storageFolder = StorageDevice.FromId(device.Id);
            device.RootFolder = storageFolder;
            return storageFolder;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"StorageDevice.FromId failed: {ex.Message}");
        }

        // Try alternative: look for removable drives that match device name
        try
        {
            var removableDrives = await KnownFolders.RemovableDevices.GetFoldersAsync();
            foreach (var drive in removableDrives)
            {
                System.Diagnostics.Debug.WriteLine($"Found removable drive: {drive.Name} at {drive.Path}");
                if (drive.Name.Contains(device.Name, StringComparison.OrdinalIgnoreCase) ||
                    device.Name.Contains(drive.Name, StringComparison.OrdinalIgnoreCase))
                {
                    device.RootFolder = drive;
                    return drive;
                }
            }

            // If only one removable device, assume it's the one
            if (removableDrives.Count == 1)
            {
                device.RootFolder = removableDrives[0];
                return removableDrives[0];
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"RemovableDevices lookup failed: {ex.Message}");
        }

        return null;
    }

    public static async Task<StorageFolder?> RefreshDeviceFolderAsync(PortableDevice device, string relativePath)
    {
        // Re-obtain fresh references to avoid stale MTP connections
        var deviceRoot = await GetDeviceStorageAsync(device);
        if (deviceRoot == null)
        {
            System.Diagnostics.Debug.WriteLine("Failed to refresh device connection");
            return null;
        }

        if (string.IsNullOrEmpty(relativePath))
        {
            return deviceRoot;
        }

        // Navigate to the relative path
        try
        {
            var pathParts = relativePath.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
            StorageFolder current = deviceRoot;

            foreach (var part in pathParts)
            {
                current = await current.GetFolderAsync(part);
            }

            System.Diagnostics.Debug.WriteLine($"Refreshed folder: {current.Path}");
            return current;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to navigate to path '{relativePath}': {ex.Message}");
            return deviceRoot; // Fall back to root
        }
    }

    public static async Task<StorageFolder?> GetOrCreatePodcastsFolderAsync(StorageFolder deviceRoot, string preferredPath = "")
    {
        try
        {
            // If a preferred path is specified, try to navigate to it
            if (!string.IsNullOrEmpty(preferredPath))
            {
                var pathParts = preferredPath.Trim('/').Split('/');
                StorageFolder current = deviceRoot;

                foreach (var part in pathParts)
                {
                    if (string.IsNullOrEmpty(part)) continue;

                    try
                    {
                        current = await current.GetFolderAsync(part);
                    }
                    catch
                    {
                        // Folder doesn't exist, try to create it
                        current = await current.CreateFolderAsync(part, CreationCollisionOption.OpenIfExists);
                    }
                }
                return current;
            }

            // Default behavior: look for common podcast/music folders
            string[] folderNames = { "Podcasts", "PODCASTS", "Music", "MUSIC", "Media", "MEDIA" };

            var folders = await deviceRoot.GetFoldersAsync();

            // Check for GARMIN folder structure
            foreach (var folder in folders)
            {
                if (folder.Name.Equals("GARMIN", StringComparison.OrdinalIgnoreCase))
                {
                    var garminFolders = await folder.GetFoldersAsync();
                    foreach (var subFolder in garminFolders)
                    {
                        if (subFolder.Name.Equals("Podcasts", StringComparison.OrdinalIgnoreCase))
                        {
                            return subFolder;
                        }
                    }
                    // Create Podcasts folder in GARMIN
                    try
                    {
                        return await folder.CreateFolderAsync("Podcasts", CreationCollisionOption.OpenIfExists);
                    }
                    catch { }
                }
            }

            // Check for standard folders
            foreach (var folder in folders)
            {
                if (folderNames.Contains(folder.Name, StringComparer.OrdinalIgnoreCase))
                {
                    return folder;
                }
            }

            // Create Podcasts folder at root
            try
            {
                return await deviceRoot.CreateFolderAsync("Podcasts", CreationCollisionOption.OpenIfExists);
            }
            catch
            {
                return deviceRoot;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error finding podcasts folder: {ex.Message}");
            return deviceRoot;
        }
    }

    public static async Task<bool> CopyFileToDeviceAsync(StorageFile sourceFile, StorageFolder destinationFolder, IProgress<double>? progress = null)
    {
        // Clean up resources before copy to help MTP stability
        GC.Collect();
        GC.WaitForPendingFinalizers();
        await Task.Delay(100); // Small delay for MTP to stabilize

        // Method 1: Try stream-based copy first (most reliable for MTP)
        bool copyCompleted = false;
        try
        {
            var destFile = await destinationFolder.CreateFileAsync(sourceFile.Name, CreationCollisionOption.ReplaceExisting);

            // Use explicit using blocks to ensure proper disposal
            using (var sourceStream = await sourceFile.OpenStreamForReadAsync())
            using (var destStream = await destFile.OpenStreamForWriteAsync())
            {
                var buffer = new byte[16384]; // 16KB buffer - smaller is more reliable for MTP
                long totalBytes = sourceStream.Length;
                long bytesCopied = 0;
                int bytesRead;

                while ((bytesRead = await sourceStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    await destStream.WriteAsync(buffer, 0, bytesRead);
                    await destStream.FlushAsync(); // Flush after each write for MTP
                    bytesCopied += bytesRead;
                    progress?.Report((double)bytesCopied / totalBytes * 100);
                }

                await destStream.FlushAsync();

                // Mark as complete BEFORE stream disposal (MTP may throw during cleanup)
                copyCompleted = (bytesCopied == totalBytes);
            }
        }
        catch (Exception ex)
        {
            // Only log as failure if we didn't complete the copy
            if (!copyCompleted)
            {
                System.Diagnostics.Debug.WriteLine($"Stream copy failed: {ex.Message}");
            }
        }

        if (copyCompleted)
        {
            System.Diagnostics.Debug.WriteLine($"Stream copy succeeded for {sourceFile.Name}");
            return true;
        }

        // Method 2: Try direct file copy
        try
        {
            var destFile = await destinationFolder.CreateFileAsync(sourceFile.Name, CreationCollisionOption.ReplaceExisting);
            await sourceFile.CopyAndReplaceAsync(destFile);
            System.Diagnostics.Debug.WriteLine($"Direct copy succeeded for {sourceFile.Name}");
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Direct copy failed: {ex.Message}");
        }

        // Method 3: Try using temporary file and move (last resort)
        try
        {
            var tempFolder = ApplicationData.Current.TemporaryFolder;
            var tempFile = await sourceFile.CopyAsync(tempFolder, sourceFile.Name, NameCollisionOption.ReplaceExisting);

            await tempFile.MoveAsync(destinationFolder, sourceFile.Name, NameCollisionOption.ReplaceExisting);
            System.Diagnostics.Debug.WriteLine($"Temp-move copy succeeded for {sourceFile.Name}");
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Temp-move copy failed: {ex.Message}");
        }

        // Method 4: Try direct file system copy if path is accessible
        try
        {
            string? destPath = destinationFolder.Path;
            if (!string.IsNullOrEmpty(destPath) && Directory.Exists(destPath))
            {
                string destFilePath = Path.Combine(destPath, sourceFile.Name);
                using var sourceStream = await sourceFile.OpenStreamForReadAsync();
                using var destStream = new FileStream(destFilePath, FileMode.Create, FileAccess.Write, FileShare.None, 16384);

                var buffer = new byte[16384];
                int bytesRead;
                while ((bytesRead = await sourceStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    await destStream.WriteAsync(buffer, 0, bytesRead);
                }

                System.Diagnostics.Debug.WriteLine($"Direct file system copy succeeded for {sourceFile.Name}");
                return true;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Direct file system copy failed: {ex.Message}");
        }

        return false;
    }

    public static string GetLastCopyError()
    {
        return _lastError;
    }

    private static string _lastError = "";
}
