using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace AutoBuilder.Editor
{
    public static class AndroidKeytoolRunner
    {
        private const string PasswordAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

        public static string FindKeytoolPath()
        {
            var isWindows = Application.platform == RuntimePlatform.WindowsEditor;
            var executableName = isWindows ? "keytool.exe" : "keytool";

            var bundledPath = Path.Combine(
                EditorApplication.applicationContentsPath,
                "PlaybackEngines",
                "AndroidPlayer",
                "OpenJDK",
                "bin",
                executableName);

            if (File.Exists(bundledPath))
            {
                return bundledPath;
            }

            var jdkPathPref = EditorPrefs.GetString("JdkPath", string.Empty);
            if (!string.IsNullOrWhiteSpace(jdkPathPref))
            {
                var prefCandidate = Path.Combine(jdkPathPref.Trim(), "bin", executableName);
                if (File.Exists(prefCandidate))
                {
                    return prefCandidate;
                }
            }

            var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
            if (!string.IsNullOrWhiteSpace(javaHome))
            {
                var envCandidate = Path.Combine(javaHome.Trim(), "bin", executableName);
                if (File.Exists(envCandidate))
                {
                    return envCandidate;
                }
            }

            return "keytool";
        }

        public static string GenerateSecurePassword(int length = 32)
        {
            var effectiveLength = Mathf.Max(24, length);
            var chars = new char[effectiveLength];
            var randomBytes = new byte[effectiveLength * 2];

            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(randomBytes);
            }

            for (var i = 0; i < effectiveLength; i++)
            {
                var value = BitConverter.ToUInt16(randomBytes, i * 2);
                chars[i] = PasswordAlphabet[value % PasswordAlphabet.Length];
            }

            return new string(chars);
        }

        public static string ComputeFileSha256(string filePath)
        {
            var bytes = File.ReadAllBytes(filePath);
            return ComputeBytesSha256(bytes);
        }

        public static string ComputeBytesSha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(bytes);
                var builder = new StringBuilder(hash.Length * 2);
                foreach (var b in hash)
                {
                    builder.Append(b.ToString("x2"));
                }

                return builder.ToString();
            }
        }

        public static GeneratedKeystoreResult GenerateKeystore(string outputPath, string keyAlias, string gameDisplayName)
        {
            var keytoolPath = FindKeytoolPath();
            var fullOutputPath = Path.GetFullPath(outputPath);
            var directory = Path.GetDirectoryName(fullOutputPath);

            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (File.Exists(fullOutputPath))
            {
                File.Delete(fullOutputPath);
            }

            var password = GenerateSecurePassword(32);
            var sanitizedCn = SanitizeDistinguishedNamePart(gameDisplayName);
            var distinguishedName = $"CN={sanitizedCn}, OU=Mobile, O=Zart Zurt Games, L=Istanbul, ST=Istanbul, C=TR";

            var generateArgs =
                $"-genkeypair -v -storetype PKCS12 -keystore \"{fullOutputPath}\" -alias \"{keyAlias}\" " +
                $"-keyalg RSA -keysize 2048 -validity 10000 -storepass \"{password}\" -keypass \"{password}\" " +
                $"-dname \"{distinguishedName}\"";

            var (genExitCode, genStdout, genStderr) = ExecuteKeytool(keytoolPath, generateArgs);
            if (genExitCode != 0 || !File.Exists(fullOutputPath))
            {
                var detail = string.IsNullOrWhiteSpace(genStderr) ? genStdout : genStderr;
                throw new InvalidOperationException($"keytool failed to generate keystore (exit code {genExitCode}): {detail}");
            }

            var verifyArgs = $"-list -v -keystore \"{fullOutputPath}\" -alias \"{keyAlias}\" -storepass \"{password}\"";
            var (verifyExitCode, verifyStdout, verifyStderr) = ExecuteKeytool(keytoolPath, verifyArgs);
            if (verifyExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(verifyStderr) ? verifyStdout : verifyStderr;
                throw new InvalidOperationException($"keytool verification failed (exit code {verifyExitCode}): {detail}");
            }

            var certSha256 = ExtractFingerprint(verifyStdout, "SHA256");
            var certSha1 = ExtractFingerprint(verifyStdout, "SHA1");
            var bytes = File.ReadAllBytes(fullOutputPath);
            var fileSha256 = ComputeBytesSha256(bytes);

            return new GeneratedKeystoreResult
            {
                FilePath = fullOutputPath,
                FileName = Path.GetFileName(fullOutputPath),
                KeyAlias = keyAlias,
                KeystorePassword = password,
                KeyPassword = password,
                FileSha256 = fileSha256,
                CertSha256 = certSha256,
                CertSha1 = certSha1,
                DistinguishedName = distinguishedName,
                KeystoreFormat = "PKCS12",
                Base64Content = Convert.ToBase64String(bytes)
            };
        }

        private static string SanitizeDistinguishedNamePart(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "Zart Zurt Game";
            }

            var cleaned = Regex.Replace(raw.Trim(), @"[,=+<>#;""\\]", "");
            return string.IsNullOrWhiteSpace(cleaned) ? "Zart Zurt Game" : cleaned;
        }

        private static string ExtractFingerprint(string keytoolOutput, string label)
        {
            if (string.IsNullOrEmpty(keytoolOutput))
            {
                return string.Empty;
            }

            var pattern = $@"^\s*{Regex.Escape(label)}:\s*(.+)$";
            var match = Regex.Match(keytoolOutput, pattern, RegexOptions.Multiline | RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value.Trim() : string.Empty;
        }

        private static (int ExitCode, string StdOut, string StdErr) ExecuteKeytool(string executablePath, string arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using (var process = Process.Start(startInfo))
            {
                if (process == null)
                {
                    throw new InvalidOperationException($"Failed to launch keytool process at '{executablePath}'.");
                }

                var stdout = process.StandardOutput.ReadToEnd();
                var stderr = process.StandardError.ReadToEnd();
                process.WaitForExit(30000);

                if (!process.HasExited)
                {
                    try
                    {
                        process.Kill();
                    }
                    catch
                    {
                    }

                    throw new TimeoutException("keytool execution timed out.");
                }

                return (process.ExitCode, stdout, stderr);
            }
        }
    }
}
