using Microsoft.Win32;
using System.Runtime.Versioning;

namespace MuseumUpdater
{
    /// <summary>
    /// Запись программы в «Программы и компоненты» (ключ Uninstall), которую создал установщик
    /// MuseumSpaceInstaller. После обновления файлов поправляем в ней версию и размер,
    /// иначе Windows и сам установщик будут считать, что стоит старая версия.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static class InstallRegistry
    {
        // ProductCode из manifest.json установщика
        private const string ProductCode = "{B2C3D4E5-F6A7-8901-BCDE-F12345678901}";
        private const string ApplicationName = "MuseumSpace";
        private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

        /// <returns>Сколько записей обновлено (0 — программа не ставилась установщиком).</returns>
        public static int Update(string installDir, string version, Action<string> log)
        {
            var updated = 0;

            // Установщик собран как x86, поэтому на 64-разрядной Windows его запись лежит в
            // WOW6432Node. Апдейтер может быть 64-разрядным, так что смотрим оба представления
            // реестра, а не только «своё».
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    using var root = hklm.OpenSubKey(UninstallPath, writable: true);
                    if (root == null)
                        continue;

                    var name = FindEntry(root, installDir);
                    if (name == null)
                        continue;

                    using var key = root.OpenSubKey(name, writable: true);
                    if (key == null)
                        continue;

                    key.SetValue("DisplayVersion", version);

                    var sizeKb = DirectorySizeKb(installDir);
                    if (sizeKb > 0)
                        key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);

                    log($"Реестр ({view}): {name} → DisplayVersion={version}, EstimatedSize={sizeKb} КБ");
                    updated++;
                }
                catch (Exception ex)
                {
                    log($"Реестр ({view}) не обновлён: {ex.Message}");
                }
            }

            if (updated == 0)
                log("Запись установщика в реестре не найдена — версия в реестре не менялась.");

            return updated;
        }

        // Сначала по ProductCode, затем по имени и папке (на случай другого кода у старых установок)
        private static string? FindEntry(RegistryKey root, string installDir)
        {
            using (var direct = root.OpenSubKey(ProductCode))
            {
                if (direct != null && PointsTo(direct, installDir))
                    return ProductCode;
            }

            foreach (var subName in root.GetSubKeyNames())
            {
                try
                {
                    using var sub = root.OpenSubKey(subName);
                    if (sub == null)
                        continue;

                    if (string.Equals(sub.GetValue("DisplayName") as string, ApplicationName, StringComparison.Ordinal)
                        && PointsTo(sub, installDir))
                        return subName;
                }
                catch
                {
                    // защищённый ключ чужой программы — пропускаем
                }
            }

            return null;
        }

        private static bool PointsTo(RegistryKey key, string installDir)
        {
            var location = (key.GetValue("InstallLocation") as string)?.Trim().TrimEnd('\\', '/');
            return !string.IsNullOrEmpty(location)
                && string.Equals(location, installDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }

        private static int DirectorySizeKb(string dir)
        {
            try
            {
                long total = 0;
                foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
                    total += file.Length;

                return (int)Math.Min(total / 1024, int.MaxValue);
            }
            catch
            {
                return 0;
            }
        }
    }
}
