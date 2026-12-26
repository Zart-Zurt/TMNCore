using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace AutoBuilder.Editor
{
    public static class PentaDeployer
    {
        public static async Task<bool> DeployToPentaAsync(string webGlBuildFolder, WebGlBuildConfigSO config, string baseName, string version)
        {
            if (config == null || !config.EnablePentaDeployment)
            {
                return false;
            }

            if (!Directory.Exists(webGlBuildFolder))
            {
                Debug.LogError($"[AutoBuilder Penta] Source build folder does not exist: {webGlBuildFolder}");
                return false;
            }

            var slug = config.GetEffectiveGameSlug();
            if (string.IsNullOrWhiteSpace(slug))
            {
                Debug.LogError("[AutoBuilder Penta] Game Slug is required for Penta HTTPS deployment.");
                return false;
            }

            var secretKey = config.GetEffectiveSecretKey();
            if (string.IsNullOrWhiteSpace(secretKey))
            {
                Debug.LogError("[AutoBuilder Penta] Editor Secret Key is required. Paste 'EDITOR / SERVER SECRET KEY (X-PENTA-SECRET-KEY)' from Penta Project Settings.");
                return false;
            }

            var cleanVersion = version.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? version : $"v{version}";
            var serverUrl = config.GetEffectiveServerUrl();
            var aspectRatio = config.GetEffectiveAspectRatio();
            var uploadEndpoint = $"{serverUrl}/api/games/{slug}/webgl/upload";

            var files = CollectBuildFiles(webGlBuildFolder);
            if (files.Count == 0)
            {
                Debug.LogError($"[AutoBuilder Penta] No deployable files found in: {webGlBuildFolder}");
                return false;
            }

            var hasIndexHtml = files.Any(fileItem => string.Equals(fileItem.RelativePath, "index.html", StringComparison.OrdinalIgnoreCase));
            if (!hasIndexHtml)
            {
                Debug.LogError($"[AutoBuilder Penta] Missing index.html in build folder: {webGlBuildFolder}");
                return false;
            }

            var orderedFiles = files
                .OrderBy(fileItem => string.Equals(fileItem.RelativePath, "index.html", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(fileItem => fileItem.RelativePath, StringComparer.OrdinalIgnoreCase)
                .ToList();

            try
            {
                using var httpClient = new HttpClient
                {
                    Timeout = TimeSpan.FromMinutes(5)
                };
                httpClient.DefaultRequestHeaders.Add("x-penta-secret-key", secretKey);

                Debug.Log($"[AutoBuilder Penta] Starting HTTPS upload to {uploadEndpoint} ({orderedFiles.Count} files, {cleanVersion})...");

                var total = orderedFiles.Count;
                for (var i = 0; i < total; i++)
                {
                    var fileItem = orderedFiles[i];
                    var isFinalFile = i == total - 1;
                    var sizeMb = fileItem.Length / (1024.0 * 1024.0);

                    Debug.Log($"[AutoBuilder Penta] Uploading ({i + 1}/{total}): {fileItem.RelativePath} ({sizeMb:F2} MB)...");

                    var uploaded = await UploadFileWithRetryAsync(
                        httpClient,
                        uploadEndpoint,
                        fileItem.FullPath,
                        fileItem.RelativePath,
                        cleanVersion,
                        baseName,
                        aspectRatio,
                        isFinalFile);

                    if (!uploaded)
                    {
                        Debug.LogError($"[AutoBuilder Penta] Failed while uploading {fileItem.RelativePath}. Aborting deployment.");
                        return false;
                    }
                }

                var webPlayerUrl = $"{serverUrl}/games/{slug}/webgl";
                Debug.Log($"[AutoBuilder Penta] WebGL build deployed and live via HTTPS! Player URL: {webPlayerUrl}");

                if (!Application.isBatchMode)
                {
                    EditorApplication.delayCall += () =>
                    {
                        var open = EditorUtility.DisplayDialog(
                            "Penta Deployment Success",
                            $"WebGL build {cleanVersion} was successfully deployed to Penta via HTTPS!\n\nOpen WebGL player in browser now?",
                            "Open in Browser",
                            "Close");

                        if (open)
                        {
                            Application.OpenURL(webPlayerUrl);
                        }
                    };
                }

                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError($"[AutoBuilder Penta] HTTPS deployment failed: {exception.Message}");
                return false;
            }
        }

        private static List<(string FullPath, string RelativePath, long Length)> CollectBuildFiles(string webGlBuildFolder)
        {
            var rootFullPath = Path.GetFullPath(webGlBuildFolder)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            var result = new List<(string FullPath, string RelativePath, long Length)>();
            foreach (var fullPath in Directory.GetFiles(rootFullPath, "*", SearchOption.AllDirectories))
            {
                var fileName = Path.GetFileName(fullPath);
                if (string.Equals(fileName, ".DS_Store", StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var relativePath = fullPath
                    .Substring(rootFullPath.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Replace('\\', '/');

                var fileInfo = new FileInfo(fullPath);
                result.Add((fullPath, relativePath, fileInfo.Length));
            }

            return result;
        }

        private static async Task<bool> UploadFileWithRetryAsync(
            HttpClient httpClient,
            string endpoint,
            string fullPath,
            string relativePath,
            string cleanVersion,
            string baseName,
            string aspectRatio,
            bool isFinalFile)
        {
            var fileBytes = File.ReadAllBytes(fullPath);
            var fileName = Path.GetFileName(fullPath);
            const int maxRetries = 3;

            for (var attempt = 1; attempt <= maxRetries; attempt++)
            {
                try
                {
                    using var formData = new MultipartFormDataContent();
                    using var fileContent = new ByteArrayContent(fileBytes);
                    formData.Add(fileContent, "file", fileName);
                    formData.Add(new StringContent(cleanVersion), "version");
                    formData.Add(new StringContent(relativePath), "relativePath");
                    formData.Add(new StringContent(isFinalFile ? "true" : "false"), "registerBuild");

                    if (isFinalFile)
                    {
                        formData.Add(new StringContent($"{baseName} WebGL {cleanVersion}"), "title");
                        formData.Add(new StringContent(aspectRatio), "aspectRatio");
                        formData.Add(new StringContent("true"), "makeActive");
                        formData.Add(new StringContent("Automated deploy via Unity AutoBuilder HTTPS"), "notes");
                    }

                    using var response = await httpClient.PostAsync(endpoint, formData);
                    var responseBody = await response.Content.ReadAsStringAsync();

                    if (response.IsSuccessStatusCode)
                    {
                        if (isFinalFile)
                        {
                            Debug.Log($"[AutoBuilder Penta] Build registered in Penta API: {responseBody}");
                        }

                        return true;
                    }

                    var statusCode = (int)response.StatusCode;
                    if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
                    {
                        Debug.LogError($"[AutoBuilder Penta] Authentication failed [{statusCode}]. Please verify 'EDITOR / SERVER SECRET KEY (X-PENTA-SECRET-KEY)' from Penta Project Settings. Response: {responseBody}");
                        return false;
                    }

                    if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
                    {
                        Debug.LogError($"[AutoBuilder Penta] File {relativePath} exceeded server upload size limit [413]. Response: {responseBody}");
                        return false;
                    }

                    if (response.StatusCode == HttpStatusCode.BadRequest)
                    {
                        Debug.LogError($"[AutoBuilder Penta] Upload rejected [400] for {relativePath}: {responseBody}");
                        return false;
                    }

                    if (statusCode >= 500 && attempt < maxRetries)
                    {
                        Debug.LogWarning($"[AutoBuilder Penta] Upload returned [{statusCode}] for {relativePath}, retrying ({attempt}/{maxRetries})...");
                        await Task.Delay(2000 * attempt);
                        continue;
                    }

                    Debug.LogError($"[AutoBuilder Penta] Upload failed [{statusCode}] for {relativePath}: {responseBody}");
                    return false;
                }
                catch (Exception exception) when (attempt < maxRetries)
                {
                    Debug.LogWarning($"[AutoBuilder Penta] Upload attempt {attempt} failed for {relativePath}: {exception.Message}. Retrying...");
                    await Task.Delay(2000 * attempt);
                }
                catch (Exception exception)
                {
                    Debug.LogError($"[AutoBuilder Penta] Could not upload {relativePath} to {endpoint}: {exception.Message}");
                    return false;
                }
            }

            return false;
        }
    }
}
