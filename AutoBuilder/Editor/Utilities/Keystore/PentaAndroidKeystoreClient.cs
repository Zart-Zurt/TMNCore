using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace AutoBuilder.Editor
{
    public static class PentaAndroidKeystoreClient
    {
        public static string GetLocalKeystorePath(string gameSlug, string fileName)
        {
            var safeSlug = SanitizePathSegment(gameSlug, "game");
            var safeFileName = SanitizeFileName(fileName, $"{safeSlug}-upload.keystore");
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                localAppData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }

            return Path.Combine(localAppData, "ZartZurt", "PentaKeystores", safeSlug, safeFileName);
        }

        public static async Task<PentaKeystoreStatusResult> CheckStatusAsync(string serverUrl, string gameSlug, string secretKey)
        {
            if (string.IsNullOrWhiteSpace(serverUrl) || string.IsNullOrWhiteSpace(gameSlug) || string.IsNullOrWhiteSpace(secretKey))
            {
                return new PentaKeystoreStatusResult
                {
                    RequestSucceeded = false,
                    ErrorMessage = "Penta Server URL, Game Slug, and Editor Secret Key are required."
                };
            }

            var endpoint = $"{serverUrl.TrimEnd('/')}/api/games/{Uri.EscapeDataString(gameSlug.Trim())}/android-keystore";
            try
            {
                using (var httpClient = CreateClient(secretKey))
                using (var response = await httpClient.GetAsync(endpoint))
                {
                    var body = await response.Content.ReadAsStringAsync();
                    var dto = TryParseJson<PentaKeystoreStatusResponseDto>(body);

                    if (!response.IsSuccessStatusCode)
                    {
                        return new PentaKeystoreStatusResult
                        {
                            RequestSucceeded = false,
                            StatusCode = (int)response.StatusCode,
                            ErrorMessage = !string.IsNullOrWhiteSpace(dto?.error) ? dto.error : $"HTTP {(int)response.StatusCode}: {body}"
                        };
                    }

                    return new PentaKeystoreStatusResult
                    {
                        RequestSucceeded = true,
                        StatusCode = (int)response.StatusCode,
                        Exists = dto != null && dto.exists,
                        GameId = dto?.gameId ?? string.Empty,
                        GameSlug = dto?.gameSlug ?? gameSlug,
                        Metadata = dto != null && dto.exists ? dto.keystore : null
                    };
                }
            }
            catch (Exception ex)
            {
                return new PentaKeystoreStatusResult
                {
                    RequestSucceeded = false,
                    ErrorMessage = $"Network error: {ex.Message}"
                };
            }
        }

        public static async Task<PentaKeystoreOperationResult> FetchAndApplyAsync(
            string serverUrl,
            string gameSlug,
            string secretKey,
            AndroidBuildConfigSO config)
        {
            var payloadResult = await FetchSecretPayloadAsync(serverUrl, gameSlug, secretKey);
            if (!payloadResult.Succeeded)
            {
                return new PentaKeystoreOperationResult
                {
                    Succeeded = false,
                    StatusCode = payloadResult.StatusCode,
                    ErrorMessage = payloadResult.ErrorMessage
                };
            }

            return VerifyWriteAndApply(gameSlug, payloadResult.Payload, payloadResult.StatusCode, config);
        }

        public static PentaKeystoreOperationResult FetchAndApplySync(
            string serverUrl,
            string gameSlug,
            string secretKey,
            AndroidBuildConfigSO config)
        {
            var payloadResult = FetchSecretPayloadAsync(serverUrl, gameSlug, secretKey).GetAwaiter().GetResult();
            if (!payloadResult.Succeeded)
            {
                return new PentaKeystoreOperationResult
                {
                    Succeeded = false,
                    StatusCode = payloadResult.StatusCode,
                    ErrorMessage = payloadResult.ErrorMessage
                };
            }

            return VerifyWriteAndApply(gameSlug, payloadResult.Payload, payloadResult.StatusCode, config);
        }

        private static async Task<(bool Succeeded, int StatusCode, string ErrorMessage, PentaKeystoreSecretPayload Payload)> FetchSecretPayloadAsync(
            string serverUrl,
            string gameSlug,
            string secretKey)
        {
            if (string.IsNullOrWhiteSpace(serverUrl) || string.IsNullOrWhiteSpace(gameSlug) || string.IsNullOrWhiteSpace(secretKey))
            {
                return (false, 0, "Penta Server URL, Game Slug, and Editor Secret Key are required.", null);
            }

            var endpoint = $"{serverUrl.TrimEnd('/')}/api/games/{Uri.EscapeDataString(gameSlug.Trim())}/android-keystore?includeSecret=true";
            try
            {
                using (var httpClient = CreateClient(secretKey))
                using (var response = await httpClient.GetAsync(endpoint).ConfigureAwait(false))
                {
                    var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var dto = TryParseJson<PentaKeystoreSecretResponseDto>(body);

                    if (!response.IsSuccessStatusCode)
                    {
                        var err = !string.IsNullOrWhiteSpace(dto?.error) ? dto.error : $"HTTP {(int)response.StatusCode}";
                        return (false, (int)response.StatusCode, err, null);
                    }

                    if (dto == null || !dto.exists || dto.keystore == null)
                    {
                        return (false, (int)response.StatusCode, "No Android keystore is registered on Penta for this game.", null);
                    }

                    return (true, (int)response.StatusCode, string.Empty, dto.keystore);
                }
            }
            catch (Exception ex)
            {
                return (false, 0, $"Failed to fetch keystore from Penta: {ex.Message}", null);
            }
        }

        private static PentaKeystoreOperationResult VerifyWriteAndApply(
            string gameSlug,
            PentaKeystoreSecretPayload ks,
            int statusCode,
            AndroidBuildConfigSO config)
        {
            if (config == null)
            {
                return new PentaKeystoreOperationResult
                {
                    Succeeded = false,
                    ErrorMessage = "AndroidBuildConfigSO is missing."
                };
            }

            byte[] keystoreBytes;
            try
            {
                keystoreBytes = Convert.FromBase64String(ks.keystoreBase64);
            }
            catch
            {
                return new PentaKeystoreOperationResult
                {
                    Succeeded = false,
                    ErrorMessage = "Received invalid base64 keystore payload from Penta."
                };
            }

            var computedSha256 = AndroidKeytoolRunner.ComputeBytesSha256(keystoreBytes);
            if (!string.Equals(computedSha256, ks.fileSha256, StringComparison.OrdinalIgnoreCase))
            {
                return new PentaKeystoreOperationResult
                {
                    Succeeded = false,
                    ErrorMessage = "Keystore integrity verification failed (SHA-256 mismatch). Aborting without modifying PlayerSettings."
                };
            }

            if (string.IsNullOrEmpty(ks.keyAlias) || string.IsNullOrEmpty(ks.keystorePassword) || string.IsNullOrEmpty(ks.keyPassword))
            {
                return new PentaKeystoreOperationResult
                {
                    Succeeded = false,
                    ErrorMessage = "Keystore payload is missing alias or password fields."
                };
            }

            var localPath = GetLocalKeystorePath(gameSlug, ks.fileName);
            WriteKeystoreAtomically(localPath, keystoreBytes, ks.fileSha256);
            ApplyToConfigAndPlayerSettings(config, localPath, ks, ks.keystorePassword, ks.keyPassword);

            return new PentaKeystoreOperationResult
            {
                Succeeded = true,
                StatusCode = statusCode,
                LocalPath = localPath,
                Metadata = ks
            };
        }

        public static async Task<PentaKeystoreOperationResult> GenerateAndUploadAsync(
            string serverUrl,
            string gameSlug,
            string secretKey,
            string gameDisplayName,
            AndroidBuildConfigSO config)
        {
            if (config == null)
            {
                return new PentaKeystoreOperationResult
                {
                    Succeeded = false,
                    ErrorMessage = "AndroidBuildConfigSO is missing."
                };
            }

            var preflight = await CheckStatusAsync(serverUrl, gameSlug, secretKey);
            if (!preflight.RequestSucceeded)
            {
                return new PentaKeystoreOperationResult
                {
                    Succeeded = false,
                    StatusCode = preflight.StatusCode,
                    ErrorMessage = $"Pre-flight status check failed: {preflight.ErrorMessage}"
                };
            }

            if (preflight.Exists)
            {
                return new PentaKeystoreOperationResult
                {
                    Succeeded = false,
                    StatusCode = (int)HttpStatusCode.Conflict,
                    ErrorMessage = "A keystore already exists and is locked on Penta for this game. Use 'Get Keystore & Apply to PlayerSettings' instead.",
                    Metadata = preflight.Metadata
                };
            }

            var safeSlug = SanitizePathSegment(gameSlug, "game");
            var finalFileName = $"{safeSlug}-upload.keystore";
            var finalPath = GetLocalKeystorePath(safeSlug, finalFileName);
            var stagingPath = $"{finalPath}.staging-{DateTime.UtcNow:yyyyMMddHHmmss}";
            var keyAlias = "upload";

            GeneratedKeystoreResult generated;
            try
            {
                generated = AndroidKeytoolRunner.GenerateKeystore(stagingPath, keyAlias, gameDisplayName);
            }
            catch (Exception ex)
            {
                TryDeleteFile(stagingPath);
                return new PentaKeystoreOperationResult
                {
                    Succeeded = false,
                    ErrorMessage = ex.Message
                };
            }

            var requestDto = new PentaKeystoreUploadRequestDto
            {
                fileName = finalFileName,
                keyAlias = generated.KeyAlias,
                keystoreBase64 = generated.Base64Content,
                keystorePassword = generated.KeystorePassword,
                keyPassword = generated.KeyPassword,
                fileSha256 = generated.FileSha256,
                certSha256 = generated.CertSha256,
                certSha1 = generated.CertSha1,
                distinguishedName = generated.DistinguishedName,
                keystoreFormat = generated.KeystoreFormat
            };

            var endpoint = $"{serverUrl.TrimEnd('/')}/api/games/{Uri.EscapeDataString(gameSlug.Trim())}/android-keystore";
            try
            {
                var jsonPayload = JsonUtility.ToJson(requestDto);
                using (var httpClient = CreateClient(secretKey))
                using (var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json"))
                using (var response = await httpClient.PostAsync(endpoint, content))
                {
                    var body = await response.Content.ReadAsStringAsync();
                    var dto = TryParseJson<PentaKeystoreStatusResponseDto>(body);

                    if (response.StatusCode == HttpStatusCode.Conflict)
                    {
                        TryDeleteFile(stagingPath);
                        return new PentaKeystoreOperationResult
                        {
                            Succeeded = false,
                            StatusCode = (int)response.StatusCode,
                            ErrorMessage = "Another keystore was already registered and locked on Penta. Unused local staging file was deleted. Use 'Get Keystore & Apply to PlayerSettings'.",
                            Metadata = dto?.keystore
                        };
                    }

                    if (!response.IsSuccessStatusCode || dto == null || dto.keystore == null)
                    {
                        Debug.LogWarning($"[AutoBuilder Keystore] Upload failed. Staging file retained at: {stagingPath}");
                        return new PentaKeystoreOperationResult
                        {
                            Succeeded = false,
                            StatusCode = (int)response.StatusCode,
                            ErrorMessage = !string.IsNullOrWhiteSpace(dto?.error) ? dto.error : $"Upload failed with HTTP {(int)response.StatusCode}."
                        };
                    }

                    if (!string.Equals(dto.keystore.fileSha256, generated.FileSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        Debug.LogWarning($"[AutoBuilder Keystore] Server SHA-256 mismatch. Staging file retained at: {stagingPath}");
                        return new PentaKeystoreOperationResult
                        {
                            Succeeded = false,
                            StatusCode = (int)response.StatusCode,
                            ErrorMessage = "Server returned a mismatched SHA-256 hash after upload."
                        };
                    }

                    var finalDirectory = Path.GetDirectoryName(finalPath);
                    if (!string.IsNullOrEmpty(finalDirectory) && !Directory.Exists(finalDirectory))
                    {
                        Directory.CreateDirectory(finalDirectory);
                    }

                    if (File.Exists(finalPath))
                    {
                        var backupPath = $"{finalPath}.{DateTime.UtcNow:yyyyMMddHHmmss}.bak";
                        File.Copy(finalPath, backupPath, true);
                        File.Delete(finalPath);
                    }

                    File.Move(stagingPath, finalPath);
                    ApplyToConfigAndPlayerSettings(config, finalPath, dto.keystore, generated.KeystorePassword, generated.KeyPassword);

                    return new PentaKeystoreOperationResult
                    {
                        Succeeded = true,
                        StatusCode = (int)response.StatusCode,
                        LocalPath = finalPath,
                        Metadata = dto.keystore
                    };
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AutoBuilder Keystore] Upload exception. Staging file retained at: {stagingPath}");
                return new PentaKeystoreOperationResult
                {
                    Succeeded = false,
                    ErrorMessage = $"Upload error: {ex.Message}"
                };
            }
        }

        private static HttpClient CreateClient(string secretKey)
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
            client.DefaultRequestHeaders.Add("x-penta-secret-key", secretKey.Trim());
            return client;
        }

        private static T TryParseJson<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                return JsonUtility.FromJson<T>(json);
            }
            catch
            {
                return null;
            }
        }

        private static void WriteKeystoreAtomically(string localPath, byte[] bytes, string expectedSha256)
        {
            var directory = Path.GetDirectoryName(localPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (File.Exists(localPath))
            {
                var existingSha = AndroidKeytoolRunner.ComputeFileSha256(localPath);
                if (!string.Equals(existingSha, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    var backupPath = $"{localPath}.{DateTime.UtcNow:yyyyMMddHHmmss}.bak";
                    File.Copy(localPath, backupPath, true);
                    Debug.LogWarning($"[AutoBuilder Keystore] Existing local keystore had a different SHA-256 and was backed up to: {backupPath}");
                }
            }

            var tempPath = $"{localPath}.tmp";
            File.WriteAllBytes(tempPath, bytes);
            if (File.Exists(localPath))
            {
                File.Delete(localPath);
            }

            File.Move(tempPath, localPath);
        }

        private static void ApplyToConfigAndPlayerSettings(
            AndroidBuildConfigSO config,
            string localPath,
            PentaKeystoreMetadata metadata,
            string keystorePassword,
            string keyPassword)
        {
            config.UseCustomKeystore = true;
            config.KeystorePath = localPath;
            config.KeyAlias = metadata.keyAlias;
            config.KeystorePassword = keystorePassword;
            config.KeyPassword = keyPassword;
            config.LastSyncedKeystoreSha256 = metadata.fileSha256;
            config.LastSyncedCertSha256 = metadata.certSha256;

            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssets();

            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = localPath;
            PlayerSettings.Android.keystorePass = keystorePassword;
            PlayerSettings.Android.keyaliasName = metadata.keyAlias;
            PlayerSettings.Android.keyaliasPass = keyPassword;
        }

        private static string SanitizePathSegment(string raw, string fallback)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return fallback;
            }

            var cleaned = Regex.Replace(raw.Trim().ToLowerInvariant(), @"[^a-z0-9._-]", "-");
            cleaned = Regex.Replace(cleaned, @"-+", "-").Trim('-');
            return string.IsNullOrEmpty(cleaned) ? fallback : cleaned;
        }

        private static string SanitizeFileName(string raw, string fallback)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return fallback;
            }

            var fileName = Path.GetFileName(raw.Trim());
            var cleaned = Regex.Replace(fileName, @"[^a-zA-Z0-9._-]", "-");
            if (string.IsNullOrEmpty(cleaned) || (!cleaned.EndsWith(".keystore", StringComparison.OrdinalIgnoreCase) && !cleaned.EndsWith(".jks", StringComparison.OrdinalIgnoreCase)))
            {
                return fallback;
            }

            return cleaned;
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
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
