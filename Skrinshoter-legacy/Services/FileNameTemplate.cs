namespace SkrinshoterClone.Services;

/// <summary>
/// Подстановка даты в шаблон имени файла: {YYYY} {YY} {MM} {DD} {hh} {mm} {ss}.
/// </summary>
public static class FileNameTemplate
{
    public static string Resolve(string template, DateTime time)
    {
        var result = string.IsNullOrWhiteSpace(template) ? "Скриншот" : template;
        result = result
            .Replace("{YYYY}", time.ToString("yyyy"))
            .Replace("{YY}", time.ToString("yy"))
            .Replace("{MM}", time.ToString("MM"))
            .Replace("{DD}", time.ToString("dd"))
            .Replace("{hh}", time.ToString("HH"))
            .Replace("{mm}", time.ToString("mm"))
            .Replace("{ss}", time.ToString("ss"));

        foreach (var c in Path.GetInvalidFileNameChars())
            result = result.Replace(c, '_');

        result = result.Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(result) ? "Скриншот" : result;
    }

    public static string EnsureUniquePath(string folder, string baseName, string extension)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, baseName + extension);
        var counter = 1;
        while (File.Exists(path))
        {
            path = Path.Combine(folder, $"{baseName} ({counter}){extension}");
            counter++;
        }

        return path;
    }
}
