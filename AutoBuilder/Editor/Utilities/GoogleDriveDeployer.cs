using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace AutoBuilder.Editor
{
    public static class GoogleDriveDeployer
    {
        private const string RefreshTokenPrefKey = "AutoBuilder_Drive_RefreshToken";
        private const string AccessTokenPrefKey = "AutoBuilder_Drive_AccessToken";
        private const string TokenExpiryUtcPrefKey = "AutoBuilder_Drive_TokenExpiryUtc";
        private const string DriveScope = "https://www.googleapis.com/auth/drive.file";
        private const int ChunkSizeBytes = 8 * 1024 * 1024;

        private static readonly HttpClient HttpClient = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false
        })
        {
            Timeout = TimeSpan.FromMinutes(15)
        };

        public static bool IsAuthorized => !string.IsNullOrEmpty(EditorPrefs.GetString(RefreshTokenPrefKey, ""));

        public static void ClearAuthorization()
        {
            EditorPrefs.DeleteKey(RefreshTokenPrefKey);
            EditorPrefs.DeleteKey(AccessTokenPrefKey);
            EditorPrefs.DeleteKey(TokenExpiryUtcPrefKey);
        }

        public static string ExtractFolderId(string folderUrlOrId)
        {
            if (string.IsNullOrWhiteSpace(folderUrlOrId))
            {
                return "";
            }

            var trimmed = folderUrlOrId.Trim();
            var folderMatch = Regex.Match(trimmed, @"/folders/([a-zA-Z0-9_-]+)");
            if (folderMatch.Success)
            {
                return folderMatch.Groups[1].Value;
            }

            var idQueryMatch = Regex.Match(trimmed, @"[?&]id=([a-zA-Z0-9_-]+)");
            if (idQueryMatch.Success)
            {
                return idQueryMatch.Groups[1].Value;
            }

            return trimmed;
        }

        public static bool TryImportClientSecretJson(string jsonFilePath, out string clientId, out string clientSecret)
        {
            clientId = "";
            clientSecret = "";

            if (string.IsNullOrWhiteSpace(jsonFilePath) || !File.Exists(jsonFilePath))
            {
                return false;
            }

            try
            {
                var json = File.ReadAllText(jsonFilePath);
                var idMatch = Regex.Match(json, @"""client_id""\s*:\s*""([^""]+)""");
                var secretMatch = Regex.Match(json, @"""client_secret""\s*:\s*""([^""]+)""");

                if (!idMatch.Success || !secretMatch.Success)
                {
                    return false;
                }

                clientId = idMatch.Groups[1].Value.Trim();
                clientSecret = secretMatch.Groups[1].Value.Trim();
                return !string.IsNullOrEmpty(clientId) && !string.IsNullOrEmpty(clientSecret);
            }
            catch (Exception exception)
            {
                Debug.LogError($"[AutoBuilder Drive] Failed to read client secret JSON: {exception.Message}");
                return false;
            }
        }

        public static async Task<bool> AuthorizeOAuthAsync(string clientId, string clientSecret)
        {
            if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            {
                Debug.LogError("[AutoBuilder Drive] Client ID and Client Secret are required for Google Drive authorization.");
                return false;
            }

            var port = GetAvailableLoopbackPort();
            var redirectUri = $"http://127.0.0.1:{port}/";

            using var listener = new HttpListener();
            listener.Prefixes.Add(redirectUri);

            try
            {
                listener.Start();
            }
            catch (Exception exception)
            {
                Debug.LogError($"[AutoBuilder Drive] Failed to start OAuth callback listener: {exception.Message}");
                return false;
            }

            var authUrl =
                "https://accounts.google.com/o/oauth2/v2/auth" +
                $"?client_id={Uri.EscapeDataString(clientId.Trim())}" +
                $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
                "&response_type=code" +
                $"&scope={Uri.EscapeDataString(DriveScope)}" +
                "&access_type=offline" +
                "&prompt=consent";

            Application.OpenURL(authUrl);
            Debug.Log("[AutoBuilder Drive] Waiting for Google OAuth consent in browser...");

            string authCode;
            try
            {
                var contextTask = listener.GetContextAsync();
                var completed = await Task.WhenAny(contextTask, Task.Delay(TimeSpan.FromMinutes(3)));
                if (completed != contextTask)
                {
                    Debug.LogError("[AutoBuilder Drive] OAuth authorization timed out.");
                    return false;
                }

                var httpContext = await contextTask;
                authCode = httpContext.Request.QueryString["code"];
                var error = httpContext.Request.QueryString["error"];

                var responseHtml = string.IsNullOrEmpty(authCode)
                    ? $"<html><body><h3>Google Drive authorization failed ({WebUtility.HtmlEncode(error ?? "unknown")}).</h3><p>You can close this tab.</p></body></html>"
                    : "<html><body><h3>Google Drive authorized!</h3><p>You can return to Unity and close this tab.</p></body></html>";

                var responseBytes = Encoding.UTF8.GetBytes(responseHtml);
                httpContext.Response.ContentType = "text/html; charset=utf-8";
                httpContext.Response.ContentLength64 = responseBytes.Length;
                await httpContext.Response.OutputStream.WriteAsync(responseBytes, 0, responseBytes.Length);
                httpContext.Response.OutputStream.Close();

                if (string.IsNullOrEmpty(authCode))
                {
                    Debug.LogError($"[AutoBuilder Drive] Google OAuth returned error: {error}");
                    return false;
                }
            }
            catch (Exception exception)
            {
                Debug.LogError($"[AutoBuilder Drive] OAuth callback failed: {exception.Message}");
                return false;
            }
            finally
            {
                if (listener.IsListening)
                {
                    listener.Stop();
                }
            }

            var tokenRequest = new Dictionary<string, string>
            {
                { "code", authCode },
                { "client_id", clientId.Trim() },
                { "client_secret", clientSecret.Trim() },
                { "redirect_uri", redirectUri },
                { "grant_type", "authorization_code" }
            };

            try
            {
                using var response = await HttpClient.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(tokenRequest));
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                {
                    Debug.LogError($"[AutoBuilder Drive] Token exchange failed ({(int)response.StatusCode}): {body}");
                    return false;
                }

                var accessToken = ExtractJsonString(body, "access_token");
                var refreshToken = ExtractJsonString(body, "refresh_token");
                var expiresIn = ExtractJsonInt(body, "expires_in", 3600);

                if (string.IsNullOrEmpty(accessToken))
                {
                    Debug.LogError("[AutoBuilder Drive] Token exchange succeeded but access_token was missing.");
                    return false;
                }

                SaveTokens(accessToken, refreshToken, expiresIn);
                Debug.Log("[AutoBuilder Drive] Google Drive OAuth authorization succeeded!");
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError($"[AutoBuilder Drive] Token exchange error: {exception.Message}");
                return false;
            }
        }

        public static async Task<bool> UploadBuildAsync(
            string zipPath,
            SteamBuildConfigSO config,
            string version,
            Action<bool, string> onCompleted = null,
            string folderOverride = "")
        {
            if (config == null)
            {
                Debug.LogError("[AutoBuilder Drive] SteamBuildConfigSO is null.");
                InvokeCompleted(onCompleted, false, "");
                return false;
            }

            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            {
                Debug.LogError($"[AutoBuilder Drive] Zip archive does not exist: {zipPath}");
                InvokeCompleted(onCompleted, false, "");
                return false;
            }

            var success = false;
            var resultUrl = "";

            try
            {
                switch (config.DriveUploadMode)
                {
                    case GoogleDriveUploadMode.LocalSyncFolder:
                        success = await UploadToLocalSyncFolderAsync(zipPath, config.DriveLocalSyncFolderPath);
                        break;
                    case GoogleDriveUploadMode.Rclone:
                        success = await UploadWithRcloneAsync(zipPath, config.DriveRcloneRemotePath);
                        break;
                    case GoogleDriveUploadMode.GoogleDriveApi:
                    default:
                        var targetFolder = string.IsNullOrWhiteSpace(folderOverride)
                            ? config.DriveFolderUrlOrId
                            : folderOverride;
                        (success, resultUrl) = await UploadViaDriveApiAsync(zipPath, targetFolder, config.DriveClientId, config.DriveClientSecret);
                        break;
                }
            }
            catch (Exception exception)
            {
                var detail = exception.InnerException != null
                    ? $"{exception.Message} ({exception.InnerException.Message})"
                    : exception.Message;
                Debug.LogError($"[AutoBuilder Drive] Upload failed: {detail}");
                success = false;
            }

            if (success && !Application.isBatchMode)
            {
                var fileName = Path.GetFileName(zipPath);
                var capturedUrl = resultUrl;
                EditorApplication.delayCall += () =>
                {
                    if (!string.IsNullOrEmpty(capturedUrl))
                    {
                        var open = EditorUtility.DisplayDialog(
                            "Google Drive Upload Success",
                            $"Build v{version} ({fileName}) was uploaded to Google Drive!\n\n{capturedUrl}",
                            "Open in Browser",
                            "Close");

                        if (open)
                        {
                            Application.OpenURL(capturedUrl);
                        }
                    }
                    else
                    {
                        EditorUtility.DisplayDialog(
                            "Google Drive Upload Success",
                            $"Build v{version} ({fileName}) was uploaded successfully!",
                            "OK");
                    }
                };
            }

            InvokeCompleted(onCompleted, success, resultUrl);
            return success;
        }

        private static async Task<bool> UploadToLocalSyncFolderAsync(string zipPath, string destinationFolder)
        {
            if (string.IsNullOrWhiteSpace(destinationFolder) || !Directory.Exists(destinationFolder))
            {
                Debug.LogError($"[AutoBuilder Drive] Local Google Drive sync folder does not exist: {destinationFolder}");
                return false;
            }

            var fileName = Path.GetFileName(zipPath);
            var targetPath = Path.Combine(destinationFolder, fileName);

            Debug.Log($"[AutoBuilder Drive] Copying '{fileName}' to sync folder '{destinationFolder}'...");
            await Task.Run(() => File.Copy(zipPath, targetPath, true));
            Debug.Log($"[AutoBuilder Drive] Copied successfully to: {targetPath}");
            return true;
        }

        private static async Task<bool> UploadWithRcloneAsync(string zipPath, string rcloneRemotePath)
        {
            if (string.IsNullOrWhiteSpace(rcloneRemotePath))
            {
                Debug.LogError("[AutoBuilder Drive] Rclone remote path is empty.");
                return false;
            }

            var remote = rcloneRemotePath.Trim();
            Debug.Log($"[AutoBuilder Drive] Uploading via rclone to '{remote}'...");
            var exitCode = await Task.Run(() => ProcessRunner.Run("rclone", $"copy \"{zipPath}\" \"{remote}\""));
            if (exitCode != 0)
            {
                Debug.LogError($"[AutoBuilder Drive] rclone exited with code {exitCode}.");
                return false;
            }

            Debug.Log($"[AutoBuilder Drive] rclone upload finished successfully to '{remote}'.");
            return true;
        }

        private static async Task<(bool success, string fileUrl)> UploadViaDriveApiAsync(
            string zipPath,
            string folderUrlOrId,
            string clientId,
            string clientSecret)
        {
            var folderId = ExtractFolderId(folderUrlOrId);
            if (string.IsNullOrEmpty(folderId))
            {
                Debug.LogError("[AutoBuilder Drive] Google Drive Folder URL or ID is empty.");
                return (false, "");
            }

            var accessToken = await GetValidAccessTokenAsync(clientId, clientSecret);
            if (string.IsNullOrEmpty(accessToken))
            {
                return (false, "");
            }

            var fileInfo = new FileInfo(zipPath);
            var fileName = fileInfo.Name;
            var totalLength = fileInfo.Length;

            var metadataJson = $"{{\"name\":\"{EscapeJsonString(fileName)}\",\"parents\":[\"{EscapeJsonString(folderId)}\"]}}";
            using var initRequest = new HttpRequestMessage(
                HttpMethod.Post,
                "https://www.googleapis.com/upload/drive/v3/files?uploadType=resumable&supportsAllDrives=true");

            initRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            initRequest.Headers.Add("X-Upload-Content-Type", "application/zip");
            initRequest.Headers.Add("X-Upload-Content-Length", totalLength.ToString());
            initRequest.Content = new StringContent(metadataJson, Encoding.UTF8, "application/json");

            using var initResponse = await HttpClient.SendAsync(initRequest);
            if (!initResponse.IsSuccessStatusCode)
            {
                var initError = await initResponse.Content.ReadAsStringAsync();
                Debug.LogError($"[AutoBuilder Drive] Failed to initiate resumable upload ({(int)initResponse.StatusCode}): {initError}");
                return (false, "");
            }

            if (initResponse.Headers.Location == null)
            {
                Debug.LogError("[AutoBuilder Drive] Google Drive upload session did not return a Location URI.");
                return (false, "");
            }

            var uploadUri = initResponse.Headers.Location.ToString();
            Debug.Log($"[AutoBuilder Drive] Starting resumable upload for '{fileName}' ({totalLength / (1024f * 1024f):F1} MB)...");

            var buffer = new byte[ChunkSizeBytes];
            long offset = 0;

            using var fileStream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            while (offset < totalLength)
            {
                var bytesRead = await fileStream.ReadAsync(buffer, 0, buffer.Length);
                if (bytesRead <= 0)
                {
                    break;
                }

                var endByte = offset + bytesRead - 1;
                using var chunkRequest = new HttpRequestMessage(HttpMethod.Put, uploadUri);
                var chunkContent = new ByteArrayContent(buffer, 0, bytesRead);
                chunkContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                chunkContent.Headers.ContentLength = bytesRead;
                chunkContent.Headers.Add("Content-Range", $"bytes {offset}-{endByte}/{totalLength}");
                chunkRequest.Content = chunkContent;

                using var chunkResponse = await HttpClient.SendAsync(chunkRequest);
                var statusCode = (int)chunkResponse.StatusCode;

                if (statusCode == 308)
                {
                    offset += bytesRead;
                    var progress = (int)Math.Round(offset * 100.0 / totalLength);
                    Debug.Log($"[AutoBuilder Drive] Uploading '{fileName}'... {progress}%");
                    continue;
                }

                var finalBody = await chunkResponse.Content.ReadAsStringAsync();
                if (chunkResponse.IsSuccessStatusCode)
                {
                    var fileId = ExtractJsonString(finalBody, "id");
                    var fileUrl = string.IsNullOrEmpty(fileId)
                        ? $"https://drive.google.com/drive/folders/{folderId}"
                        : $"https://drive.google.com/file/d/{fileId}/view";

                    Debug.Log($"[AutoBuilder Drive] Upload complete (100%): {fileUrl}");
                    return (true, fileUrl);
                }

                Debug.LogError($"[AutoBuilder Drive] Chunk upload failed ({statusCode}): {finalBody}");
                return (false, "");
            }

            Debug.LogError("[AutoBuilder Drive] Upload loop ended unexpectedly without completion response.");
            return (false, "");
        }

        private static async Task<string> GetValidAccessTokenAsync(string clientId, string clientSecret)
        {
            var accessToken = EditorPrefs.GetString(AccessTokenPrefKey, "");
            var refreshToken = EditorPrefs.GetString(RefreshTokenPrefKey, "");
            var expiryString = EditorPrefs.GetString(TokenExpiryUtcPrefKey, "");

            if (!string.IsNullOrEmpty(accessToken) &&
                long.TryParse(expiryString, out var expiryTicks) &&
                DateTime.UtcNow.Ticks < expiryTicks - TimeSpan.FromMinutes(2).Ticks)
            {
                return accessToken;
            }

            if (string.IsNullOrEmpty(refreshToken))
            {
                Debug.LogError("[AutoBuilder Drive] Google Drive is not authorized. Click 'Authorize Google Drive' in AutoBuilder settings first.");
                return "";
            }

            if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            {
                Debug.LogError("[AutoBuilder Drive] Client ID and Client Secret are required to refresh Google Drive access token.");
                return "";
            }

            var refreshRequest = new Dictionary<string, string>
            {
                { "client_id", clientId.Trim() },
                { "client_secret", clientSecret.Trim() },
                { "refresh_token", refreshToken },
                { "grant_type", "refresh_token" }
            };

            try
            {
                using var response = await HttpClient.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(refreshRequest));
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                {
                    Debug.LogError($"[AutoBuilder Drive] Failed to refresh token ({(int)response.StatusCode}): {body}");
                    return "";
                }

                var newAccessToken = ExtractJsonString(body, "access_token");
                var expiresIn = ExtractJsonInt(body, "expires_in", 3600);
                if (string.IsNullOrEmpty(newAccessToken))
                {
                    Debug.LogError("[AutoBuilder Drive] Token refresh response did not include access_token.");
                    return "";
                }

                SaveTokens(newAccessToken, "", expiresIn);
                return newAccessToken;
            }
            catch (Exception exception)
            {
                Debug.LogError($"[AutoBuilder Drive] Token refresh error: {exception.Message}");
                return "";
            }
        }

        private static void SaveTokens(string accessToken, string refreshToken, int expiresInSeconds)
        {
            var expiryTicks = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresInSeconds)).Ticks;
            EditorPrefs.SetString(AccessTokenPrefKey, accessToken);
            EditorPrefs.SetString(TokenExpiryUtcPrefKey, expiryTicks.ToString());

            if (!string.IsNullOrEmpty(refreshToken))
            {
                EditorPrefs.SetString(RefreshTokenPrefKey, refreshToken);
            }
        }

        private static int GetAvailableLoopbackPort()
        {
            var tcpListener = new TcpListener(IPAddress.Loopback, 0);
            tcpListener.Start();
            var port = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
            tcpListener.Stop();
            return port;
        }

        private static string ExtractJsonString(string json, string key)
        {
            if (string.IsNullOrEmpty(json))
            {
                return "";
            }

            var match = Regex.Match(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*\"([^\"]*)\"");
            return match.Success ? match.Groups[1].Value : "";
        }

        private static int ExtractJsonInt(string json, string key, int fallback)
        {
            if (string.IsNullOrEmpty(json))
            {
                return fallback;
            }

            var match = Regex.Match(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*(\\d+)");
            return match.Success && int.TryParse(match.Groups[1].Value, out var value) ? value : fallback;
        }

        private static string EscapeJsonString(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "";
            }

            return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static void InvokeCompleted(Action<bool, string> onCompleted, bool success, string resultUrl)
        {
            if (onCompleted == null)
            {
                return;
            }

            if (Application.isBatchMode)
            {
                onCompleted.Invoke(success, resultUrl);
                return;
            }

            EditorApplication.delayCall += () => onCompleted.Invoke(success, resultUrl);
        }
    }
}
