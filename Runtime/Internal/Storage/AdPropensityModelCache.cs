using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Asparagus.Sdk.Internal.Storage
{
    /// <summary>
    /// URL-keyed atomic disk cache for downloaded <c>.sentis</c> ad propensity models.
    /// Stores the active model under <c>&lt;baseDirectory&gt;/asparagus_models/&lt;sha256&gt;.sentis</c>
    /// paired with <c>&lt;sha256&gt;.url</c> and prunes superseded model URLs automatically (Principle 5).
    /// All methods MUST execute strictly off Unity's main thread on <c>AsparagusWorker</c>.
    /// </summary>
    public sealed class AdPropensityModelCache
    {
        public const string SubdirectoryName = "asparagus_models";
        public const int MaxModelBytes = 67108864; // 64 MiB defensive cap

        private static readonly char[] HexChars = "0123456789abcdef".ToCharArray();

        private readonly string _cacheDirectory;

        public AdPropensityModelCache(string baseDirectory)
        {
            string root = string.IsNullOrEmpty(baseDirectory) ? Path.GetTempPath() : baseDirectory;
            _cacheDirectory = Path.Combine(root, SubdirectoryName);
        }

        public string CacheDirectory
        {
            get { return _cacheDirectory; }
        }

        public bool TryLoadCachedModel(string url, out byte[] modelBytes)
        {
            modelBytes = null;
            if (string.IsNullOrEmpty(url))
            {
                return false;
            }

            try
            {
                if (!Directory.Exists(_cacheDirectory))
                {
                    return false;
                }

                string hash = ComputeUrlHashHex(url);
                string modelPath = Path.Combine(_cacheDirectory, hash + ".sentis");
                string urlPath = Path.Combine(_cacheDirectory, hash + ".url");

                if (!File.Exists(modelPath) || !File.Exists(urlPath))
                {
                    return false;
                }

                string storedUrl = File.ReadAllText(urlPath, System.Text.Encoding.UTF8);
                if (!string.Equals(storedUrl, url, StringComparison.Ordinal))
                {
                    return false;
                }

                FileInfo info = new FileInfo(modelPath);
                if (info.Length <= 0L || info.Length > MaxModelBytes)
                {
                    return false;
                }

                byte[] bytes = File.ReadAllBytes(modelPath);
                if (bytes == null || bytes.Length <= 0 || bytes.Length > MaxModelBytes)
                {
                    return false;
                }

                modelBytes = bytes;
                return true;
            }
            catch
            {
                modelBytes = null;
                return false;
            }
        }

        public bool SaveModelToCache(string url, byte[] modelBytes)
        {
            if (string.IsNullOrEmpty(url)
                || modelBytes == null
                || modelBytes.Length <= 0
                || modelBytes.Length > MaxModelBytes)
            {
                return false;
            }

            string hash = ComputeUrlHashHex(url);
            string modelPath = Path.Combine(_cacheDirectory, hash + ".sentis");
            string modelTempPath = modelPath + ".tmp";
            string urlPath = Path.Combine(_cacheDirectory, hash + ".url");
            string urlTempPath = urlPath + ".tmp";

            try
            {
                if (!Directory.Exists(_cacheDirectory))
                {
                    Directory.CreateDirectory(_cacheDirectory);
                }

                using (FileStream fs = new FileStream(modelTempPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192))
                {
                    fs.Write(modelBytes, 0, modelBytes.Length);
                    fs.Flush();
                }

                byte[] urlBytes = System.Text.Encoding.UTF8.GetBytes(url);
                using (FileStream ufs = new FileStream(urlTempPath, FileMode.Create, FileAccess.Write, FileShare.None, 256))
                {
                    ufs.Write(urlBytes, 0, urlBytes.Length);
                    ufs.Flush();
                }

                ReplaceFile(modelTempPath, modelPath);
                ReplaceFile(urlTempPath, urlPath);

                PruneSupersededFiles(hash);
                return true;
            }
            catch
            {
                SafeDeleteFile(modelTempPath);
                SafeDeleteFile(urlTempPath);
                return false;
            }
        }

        public static string ComputeUrlHashHex(string url)
        {
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(url ?? string.Empty);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(utf8);
                char[] chars = new char[hash.Length * 2];
                for (int i = 0; i < hash.Length; i++)
                {
                    byte b = hash[i];
                    chars[i * 2] = HexChars[(b >> 4) & 0x0F];
                    chars[i * 2 + 1] = HexChars[b & 0x0F];
                }
                return new string(chars);
            }
        }

        private void PruneSupersededFiles(string keepHash)
        {
            try
            {
                string keepModel = keepHash + ".sentis";
                string keepUrl = keepHash + ".url";
                string[] files = Directory.GetFiles(_cacheDirectory);
                for (int i = 0; i < files.Length; i++)
                {
                    string fileName = Path.GetFileName(files[i]);
                    if (!string.Equals(fileName, keepModel, StringComparison.Ordinal)
                        && !string.Equals(fileName, keepUrl, StringComparison.Ordinal))
                    {
                        SafeDeleteFile(files[i]);
                    }
                }
            }
            catch
            {
            }
        }

        private static void ReplaceFile(string tempPath, string targetPath)
        {
            if (File.Exists(targetPath))
            {
                SafeDeleteFile(targetPath);
            }
            File.Move(tempPath, targetPath);
        }

        private static void SafeDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }
    }
}
