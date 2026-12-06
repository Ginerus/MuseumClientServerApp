// Явные using нужны: в WPF-проектах неявный System.IO отключён.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace MuseumUpdate
{
    /// <summary>
    /// Манифест релиза (manifest.json). Создаётся скриптом tools/build-release.ps1
    /// и лежит в GitHub Release рядом с архивом.
    /// Этот файл подключён и в клиент, и в апдейтер, чтобы формат не разъезжался.
    /// </summary>
    public sealed class UpdateManifest
    {
        public string Version { get; set; } = "";
        public ArchiveInfo Archive { get; set; } = new();

        /// <summary>Относительный путь (через "/") → SHA256 в hex.</summary>
        public Dictionary<string, string> Files { get; set; } = new();

        public sealed class ArchiveInfo
        {
            public string Name { get; set; } = "";
            public string Sha256 { get; set; } = "";
        }

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };

        public static UpdateManifest Parse(string json)
        {
            var manifest = JsonSerializer.Deserialize<UpdateManifest>(json, JsonOptions)
                           ?? throw new InvalidDataException("Манифест пуст.");

            if (string.IsNullOrWhiteSpace(manifest.Version) ||
                string.IsNullOrWhiteSpace(manifest.Archive?.Name) ||
                string.IsNullOrWhiteSpace(manifest.Archive.Sha256) ||
                manifest.Files == null || manifest.Files.Count == 0)
            {
                throw new InvalidDataException("Манифест повреждён или неполон.");
            }

            return manifest;
        }

        public static UpdateManifest Load(string path) => Parse(File.ReadAllText(path));

        public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
    }

    public static class UpdateHash
    {
        public static string Sha256OfFile(string path)
        {
            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 81920, FileOptions.SequentialScan);

            return Convert.ToHexString(SHA256.HashData(stream));
        }

        public static bool Same(string a, string b) =>
            string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Склеивает корневую папку и относительный путь из манифеста/архива и
        /// не даёт выйти за пределы корня ("..", абсолютные пути, zip-slip).
        /// </summary>
        public static string SafeCombine(string root, string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
                throw new InvalidDataException("Пустой путь файла.");

            var normalized = relativePath.Replace('/', Path.DirectorySeparatorChar)
                                         .Replace('\\', Path.DirectorySeparatorChar);

            if (Path.IsPathRooted(normalized))
                throw new InvalidDataException($"Недопустимый путь в обновлении: {relativePath}");

            var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)
                           + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(rootFull, normalized));

            if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Недопустимый путь в обновлении: {relativePath}");

            return full;
        }

        /// <summary>
        /// Проверяет, что в папке есть все файлы из манифеста с верными хэшами.
        /// Возвращает список проблем; пустой список = всё цело.
        /// </summary>
        public static List<string> VerifyDirectory(string dir, UpdateManifest manifest)
        {
            var problems = new List<string>();

            foreach (var (relative, expected) in manifest.Files)
            {
                string path;
                try
                {
                    path = SafeCombine(dir, relative);
                }
                catch (InvalidDataException ex)
                {
                    problems.Add(ex.Message);
                    continue;
                }

                if (!File.Exists(path))
                {
                    problems.Add($"Нет файла: {relative}");
                    continue;
                }

                if (!Same(Sha256OfFile(path), expected))
                    problems.Add($"Не совпал хэш: {relative}");
            }

            return problems;
        }
    }
}
