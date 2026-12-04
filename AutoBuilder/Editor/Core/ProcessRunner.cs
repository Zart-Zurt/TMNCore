using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace AutoBuilder.Editor
{
    public static class ProcessRunner
    {
        public static int Run(string executable, string arguments, string workingDirectory = "", bool createNoWindow = true)
        {
            try
            {
                var startInfo = new ProcessStartInfo(executable, arguments)
                {
                    WorkingDirectory = string.IsNullOrEmpty(workingDirectory) ? Path.GetDirectoryName(executable) : workingDirectory,
                    UseShellExecute = false,
                    CreateNoWindow = createNoWindow,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using (var process = new Process())
                {
                    process.StartInfo = startInfo;
                    process.OutputDataReceived += (_, e) =>
                    {
                        if (!string.IsNullOrEmpty(e.Data))
                        {
                            Debug.Log($"[ProcessRunner Output] {e.Data}");
                        }
                    };
                    process.ErrorDataReceived += (_, e) =>
                    {
                        if (!string.IsNullOrEmpty(e.Data))
                        {
                            Debug.LogError($"[ProcessRunner Error] {e.Data}");
                        }
                    };

                    if (!process.Start())
                    {
                        return -1;
                    }

                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.WaitForExit();
                    return process.ExitCode;
                }
            }
            catch (Exception exception)
            {
                Debug.LogError($"[AutoBuilder] Failed to run process '{executable}': {exception.Message}");
                return -1;
            }
        }

        public static void RunDetached(string executable, string arguments, string workingDirectory = "")
        {
            try
            {
                var startInfo = new ProcessStartInfo(executable, arguments)
                {
                    WorkingDirectory = string.IsNullOrEmpty(workingDirectory) ? Path.GetDirectoryName(executable) : workingDirectory,
                    UseShellExecute = true,
                    CreateNoWindow = false
                };

                Process.Start(startInfo);
            }
            catch (Exception exception)
            {
                Debug.LogError($"[AutoBuilder] Failed to launch detached process '{executable}': {exception.Message}");
            }
        }

        public static bool CreateZipWithTar(string sourceFolder, string targetZipPath)
        {
            try
            {
                var parentDir = Path.GetDirectoryName(sourceFolder);
                var folderName = Path.GetFileName(sourceFolder);
                var args = $"-a -c -f \"{targetZipPath}\" -C \"{parentDir}\" \"{folderName}\"";

                var code = Run("tar.exe", args, parentDir, true);
                return code == 0;
            }
            catch (Exception exception)
            {
                Debug.LogError($"[AutoBuilder] Tar compression failed: {exception.Message}");
                return false;
            }
        }

        public static bool CreateZipClean(string sourceFolder, string targetZipPath)
        {
            try
            {
                if (!Directory.Exists(sourceFolder))
                {
                    Debug.LogError($"[AutoBuilder] Source folder for zip does not exist: {sourceFolder}");
                    return false;
                }

                if (File.Exists(targetZipPath))
                {
                    DeleteFileWithRetries(targetZipPath);
                }

                var parentDir = Path.GetDirectoryName(targetZipPath);
                if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                {
                    Directory.CreateDirectory(parentDir);
                }

                var normalizedRoot = Path.GetFullPath(sourceFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var allFiles = Directory.GetFiles(normalizedRoot, "*", SearchOption.AllDirectories);

                using (var archive = ZipFile.Open(targetZipPath, ZipArchiveMode.Create))
                {
                    foreach (var filePath in allFiles)
                    {
                        var relativePath = filePath.Substring(normalizedRoot.Length + 1);
                        if (relativePath.IndexOf("_BurstDebugInformation_DoNotShip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            relativePath.IndexOf("_BackUpThisFolder_ButDontShipItWithYourGame", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            continue;
                        }

                        var entryName = relativePath.Replace('\\', '/');
                        archive.CreateEntryFromFile(filePath, entryName, System.IO.Compression.CompressionLevel.Optimal);
                    }
                }

                return File.Exists(targetZipPath);
            }
            catch (Exception exception)
            {
                Debug.LogError($"[AutoBuilder] Clean zip compression failed: {exception.Message}");
                return false;
            }
        }

        public static void KillRunningProcesses(string baseName)
        {
            var cleanName = baseName.Replace("_v", "").Replace("_", "").Trim();

            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    var name = process.ProcessName;
                    if ((!string.IsNullOrEmpty(baseName) && name.StartsWith(baseName, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(cleanName) && name.Contains(cleanName, StringComparison.OrdinalIgnoreCase)) ||
                        name.Equals("WindowsPlayer", StringComparison.OrdinalIgnoreCase))
                    {
                        process.Kill();
                        process.WaitForExit();
                    }
                }
                catch
                {
                }
            }
        }

        public static void DeleteDirectoryWithRetries(string dirPath, int maxRetries = 10, int delayMs = 200)
        {
            for (var i = 0; i < maxRetries; i++)
            {
                try
                {
                    if (Directory.Exists(dirPath))
                    {
                        Directory.Delete(dirPath, true);
                    }

                    return;
                }
                catch (IOException)
                {
                    if (i == maxRetries - 1)
                    {
                        throw;
                    }

                    Thread.Sleep(delayMs);
                }
            }
        }

        public static void DeleteFileWithRetries(string filePath, int maxRetries = 10, int delayMs = 200)
        {
            for (var i = 0; i < maxRetries; i++)
            {
                try
                {
                    if (File.Exists(filePath))
                    {
                        File.Delete(filePath);
                    }

                    return;
                }
                catch (IOException)
                {
                    if (i == maxRetries - 1)
                    {
                        throw;
                    }

                    Thread.Sleep(delayMs);
                }
            }
        }

        public static void CopyDirectory(string sourceDir, string destinationDir, string excludeFileName = "")
        {
            var dir = new DirectoryInfo(sourceDir);
            var dirs = dir.GetDirectories();

            if (!Directory.Exists(destinationDir))
            {
                Directory.CreateDirectory(destinationDir);
            }

            foreach (var file in dir.GetFiles())
            {
                if (!string.IsNullOrEmpty(excludeFileName) && file.Name.Equals(excludeFileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var targetFilePath = Path.Combine(destinationDir, file.Name);
                file.CopyTo(targetFilePath, true);
            }

            foreach (var subDir in dirs)
            {
                var newDestinationDir = Path.Combine(destinationDir, subDir.Name);
                CopyDirectory(subDir.FullName, newDestinationDir, excludeFileName);
            }
        }
    }
}
