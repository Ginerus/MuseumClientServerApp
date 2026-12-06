using MuseumUpdate;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MuseumUpdater
{
    /// <summary>
    /// Применяет скачанное и проверенное обновление.
    /// Запускается клиентом из временной папки:
    ///   MuseumUpdater.exe --pid 1234 --source "C:\...\1.0.1" --target "C:\Program Files\Museum" --exe "C:\...\MuseumSpace.exe"
    ///
    /// Порядок: ждём закрытия клиента → заново проверяем хэши → бэкап →
    /// копирование → при любой ошибке откат → перезапуск клиента.
    /// </summary>
    internal static class Program
    {
        // Настройки пользователя при обновлении не затираем.
        private const string KeepIfExists = "AppSettings.json";
        private const string InstalledManifestName = "update-manifest.json";

        private static string _logPath = "";

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        private static int Main(string[] args)
        {
            var opts = ParseArgs(args);
            if (!opts.TryGetValue("--pid", out var pidText) || !int.TryParse(pidText, out var pid) ||
                !opts.TryGetValue("--source", out var source) ||
                !opts.TryGetValue("--target", out var target) ||
                !opts.TryGetValue("--exe", out var exe))
            {
                Message("Неверные параметры запуска обновления.");
                return 2;
            }

            var workRoot = Path.GetDirectoryName(source.TrimEnd('\\', '/')) ?? Path.GetTempPath();
            Directory.CreateDirectory(workRoot);
            _logPath = Path.Combine(workRoot, "update.log");

            var backupDir = Path.Combine(workRoot, "backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var restored = new List<string>();   // файлы, которые были в программе и перезаписаны/удалены
            var created = new List<string>();    // файлы, которых раньше не было

            try
            {
                Log($"Старт обновления. source={source}; target={target}");

                if (!WaitForExit(pid, TimeSpan.FromSeconds(60)))
                {
                    Message("Не удалось дождаться закрытия программы. Закройте её и повторите обновление.");
                    return 1;
                }

                var manifest = UpdateManifest.Load(Path.Combine(source, "manifest.json"));
                var packageDir = Path.Combine(source, "package");

                // Повторная проверка прямо перед установкой: между скачиванием и
                // этим моментом файлы во временной папке мог изменить кто угодно.
                var problems = UpdateHash.VerifyDirectory(packageDir, manifest);
                if (problems.Count > 0)
                {
                    Log("Проверка перед установкой не пройдена: " + string.Join("; ", problems));
                    Message("Файлы обновления не прошли проверку целостности. Программа не изменена.\n\n" +
                            string.Join("\n", problems.Take(5)));
                    Restart(exe);
                    return 1;
                }

                // Что устарело: файлы прошлой версии, которых нет в новой.
                var toDelete = new List<string>();
                var installedManifestPath = Path.Combine(target, InstalledManifestName);
                if (File.Exists(installedManifestPath))
                {
                    try
                    {
                        var previous = UpdateManifest.Load(installedManifestPath);
                        var current = new HashSet<string>(manifest.Files.Keys, StringComparer.OrdinalIgnoreCase);
                        toDelete.AddRange(previous.Files.Keys.Where(k =>
                            !current.Contains(k) &&
                            !k.Equals(KeepIfExists, StringComparison.OrdinalIgnoreCase)));
                    }
                    catch (Exception ex)
                    {
                        Log("Старый манифест не прочитан, лишние файлы не удаляем: " + ex.Message);
                    }
                }

                // ---- Установка ----
                foreach (var relative in toDelete)
                {
                    var path = UpdateHash.SafeCombine(target, relative);
                    if (!File.Exists(path)) continue;

                    Backup(target, backupDir, relative, restored);
                    Retry(() => File.Delete(path));
                    Log("Удалён: " + relative);
                }

                foreach (var relative in manifest.Files.Keys)
                {
                    var from = UpdateHash.SafeCombine(packageDir, relative);
                    var to = UpdateHash.SafeCombine(target, relative);

                    var exists = File.Exists(to);

                    if (exists && relative.Equals(KeepIfExists, StringComparison.OrdinalIgnoreCase))
                        continue; // настройки пользователя оставляем

                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);

                    if (exists)
                        Backup(target, backupDir, relative, restored);
                    else
                        created.Add(relative);

                    Retry(() => File.Copy(from, to, overwrite: true));
                }

                // Запоминаем, какие файлы поставили, — для чистки при следующем обновлении.
                var installedManifest = Path.Combine(target, InstalledManifestName);
                Retry(() => File.WriteAllText(installedManifest, manifest.ToJson()));

                // Контроль: в папке программы теперь ровно то, что в манифесте
                // (кроме сохранённых настроек).
                var after = UpdateHash.VerifyDirectory(target, ManifestWithoutKept(manifest));
                if (after.Count > 0)
                    throw new InvalidOperationException("После копирования файлы не совпали: " + string.Join("; ", after.Take(3)));

                Log($"Обновление до {manifest.Version} установлено.");

                TryDelete(source);
                TryDelete(backupDir);

                Restart(exe);
                return 0;
            }
            catch (Exception ex)
            {
                Log("ОШИБКА: " + ex);
                var rolledBack = Rollback(target, backupDir, restored, created);

                Message(
                    "Не удалось установить обновление: " + ex.Message + "\n\n" +
                    (rolledBack
                        ? "Прежняя версия восстановлена."
                        : "Восстановить прежнюю версию автоматически не удалось. Подробности: " + _logPath));

                Restart(exe);
                return 1;
            }
        }

        // ---------- откат ----------

        private static bool Rollback(string target, string backupDir, List<string> restored, List<string> created)
        {
            var ok = true;

            foreach (var relative in created)
            {
                try
                {
                    var path = UpdateHash.SafeCombine(target, relative);
                    if (File.Exists(path)) Retry(() => File.Delete(path));
                }
                catch (Exception ex)
                {
                    ok = false;
                    Log($"Откат: не удалён {relative}: {ex.Message}");
                }
            }

            foreach (var relative in restored)
            {
                try
                {
                    var from = UpdateHash.SafeCombine(backupDir, relative);
                    var to = UpdateHash.SafeCombine(target, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    Retry(() => File.Copy(from, to, overwrite: true));
                }
                catch (Exception ex)
                {
                    ok = false;
                    Log($"Откат: не восстановлен {relative}: {ex.Message}");
                }
            }

            Log(ok ? "Откат выполнен." : "Откат выполнен с ошибками.");
            return ok;
        }

        // ---------- вспомогательное ----------

        private static void Backup(string target, string backupDir, string relative, List<string> restored)
        {
            var from = UpdateHash.SafeCombine(target, relative);
            var to = UpdateHash.SafeCombine(backupDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to, overwrite: true);
            restored.Add(relative);
        }

        private static UpdateManifest ManifestWithoutKept(UpdateManifest source)
        {
            var copy = new UpdateManifest
            {
                Version = source.Version,
                Archive = source.Archive,
                Files = source.Files
                    .Where(f => !f.Key.Equals(KeepIfExists, StringComparison.OrdinalIgnoreCase))
                    .ToDictionary(f => f.Key, f => f.Value)
            };
            return copy;
        }

        private static bool WaitForExit(int pid, TimeSpan timeout)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                return process.WaitForExit(timeout);
            }
            catch (ArgumentException)
            {
                return true; // процесса уже нет
            }
        }

        /// <summary>Антивирус или проводник могут ненадолго держать файл — пробуем несколько раз.</summary>
        private static void Retry(Action action)
        {
            const int attempts = 10;
            for (var i = 1; ; i++)
            {
                try
                {
                    action();
                    return;
                }
                catch (Exception ex) when (i < attempts && (ex is IOException || ex is UnauthorizedAccessException))
                {
                    Thread.Sleep(500);
                }
            }
        }

        /// <summary>
        /// Перезапуск через explorer.exe: программа стартует с обычными правами
        /// пользователя, а не с правами администратора, под которыми работает апдейтер.
        /// </summary>
        private static void Restart(string exe)
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log("Не удалось перезапустить программу: " + ex.Message);
            }
        }

        private static Dictionary<string, string> ParseArgs(string[] args)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i + 1 < args.Length; i += 2)
                result[args[i]] = args[i + 1];
            return result;
        }

        private static void TryDelete(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
            catch (Exception ex)
            {
                Log($"Не удалена папка {dir}: {ex.Message}");
            }
        }

        private static void Log(string text)
        {
            try
            {
                File.AppendAllText(_logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}{Environment.NewLine}");
            }
            catch
            {
                // лог не должен ломать обновление
            }
        }

        private static void Message(string text)
        {
            Log("Сообщение пользователю: " + text);

            try
            {
                MessageBoxW(IntPtr.Zero, text, "Museum Space — обновление", 0x40 /* MB_ICONINFORMATION */);
            }
            catch (Exception ex)
            {
                // Окно не показалось — не должно мешать откату и перезапуску.
                Log("Не удалось показать окно: " + ex.Message);
            }
        }
    }
}
