using System.Diagnostics;
using System.Windows.Media.Imaging;
using SkrinshoterClone.Models;

namespace SkrinshoterClone.Services;

public static class ScreenshotSaver
{
    public static string Save(BitmapSource image, AppSettings settings)
    {
        var folder = settings.ScreenshotsPath;
        Directory.CreateDirectory(folder);
        var extension = settings.ScreenshotFormat == "jpg" ? ".jpg" : ".png";
        var baseName = FileNameTemplate.Resolve(settings.ScreenshotFileNameTemplate, DateTime.Now);
        var path = FileNameTemplate.EnsureUniquePath(folder, baseName, extension);
        Encode(image, path, settings.JpegQuality);
        return path;
    }

    public static void Encode(BitmapSource image, string path, int jpegQuality)
    {
        BitmapEncoder encoder = Path.GetExtension(path).Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            ? new JpegBitmapEncoder { QualityLevel = Math.Clamp(jpegQuality, 30, 100) }
            : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    public static bool TryCopyToClipboard(BitmapSource image)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                var data = new System.Windows.DataObject();
                data.SetImage(image);

                // Просим Windows не добавлять снимок в историю буфера и облачную синхронизацию.
                data.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4]));
                data.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4]));

                System.Windows.Clipboard.SetDataObject(data, true);
                return true;
            }
            catch
            {
                Thread.Sleep(70);
            }
        }

        return false;
    }

    /// <summary>
    /// Пытается прочитать изображение из буфера обмена. Буфер часто бывает
    /// занят другим приложением, поэтому делаем несколько попыток.
    /// </summary>
    public static BitmapSource? TryGetClipboardImage()
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (!System.Windows.Clipboard.ContainsImage())
                    return null;

                var image = System.Windows.Clipboard.GetImage();
                if (image == null)
                    return null;

                if (image.CanFreeze)
                    image.Freeze();
                return image;
            }
            catch
            {
                Thread.Sleep(70);
            }
        }

        return null;
    }

    public static void OpenFile(string path)
    {
        try
        {
            // Explorer ожидает /select,<путь>; кавычки должны быть только вокруг
            // пути, иначе он открывает папку по умолчанию (Документы).
            var info = new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = true,
                Arguments = $"/select,\"{path}\""
            };
            Process.Start(info);
        }
        catch
        {
            // ignore
        }
    }

    public static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var info = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
            info.ArgumentList.Add(folder);
            Process.Start(info);
        }
        catch
        {
            // ignore
        }
    }
}
