using Microsoft.Win32;

namespace SkrinshoterClone.Services;

public static class AutostartService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Skrinshoter";
    private const string CompactValueName = "SkrinshoterCompact";
    private const string LegacyValueName = "SkrinshoterClone";

    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKey);

            // Убираем записи от прежних имён, чтобы не было двух автозапусков.
            key.DeleteValue(CompactValueName, throwOnMissingValue: false);
            key.DeleteValue(LegacyValueName, throwOnMissingValue: false);

            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exe))
                    key.SetValue(ValueName, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Автозапуск — необязательная функция; ошибка реестра не должна ронять приложение.
        }
    }
}
