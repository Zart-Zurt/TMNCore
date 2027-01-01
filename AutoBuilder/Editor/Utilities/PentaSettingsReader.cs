using System;
using UnityEditor;
using UnityEngine;

namespace AutoBuilder.Editor
{
    public static class PentaSettingsReader
    {
        public static string GetServerUrl()
        {
            var serializedObject = GetPentaSettingsSerializedObject();
            if (serializedObject == null)
            {
                return string.Empty;
            }

            var prop = serializedObject.FindProperty("serverUrl");
            return prop != null ? prop.stringValue.TrimEnd('/') : string.Empty;
        }

        public static string GetGameId()
        {
            var serializedObject = GetPentaSettingsSerializedObject();
            if (serializedObject == null)
            {
                return string.Empty;
            }

            var prop = serializedObject.FindProperty("gameId");
            return prop != null ? prop.stringValue.Trim() : string.Empty;
        }

        public static string GetApiKey()
        {
            var serializedObject = GetPentaSettingsSerializedObject();
            if (serializedObject == null)
            {
                return string.Empty;
            }

            var prop = serializedObject.FindProperty("apiKey");
            return prop != null ? prop.stringValue.Trim() : string.Empty;
        }

        public static string GetEditorSecretKey(string gameIdOverride = null)
        {
            var envSecret = Environment.GetEnvironmentVariable("PENTA_SECRET_KEY");
            if (!string.IsNullOrWhiteSpace(envSecret))
            {
                return envSecret.Trim();
            }

            envSecret = Environment.GetEnvironmentVariable("AUTOBUILDER_PENTA_SECRET_KEY");
            if (!string.IsNullOrWhiteSpace(envSecret))
            {
                return envSecret.Trim();
            }

            var effectiveGameId = !string.IsNullOrWhiteSpace(gameIdOverride)
                ? gameIdOverride.Trim()
                : GetGameId();

            if (!string.IsNullOrEmpty(effectiveGameId))
            {
                var perGameSecret = EditorPrefs.GetString($"Penta_EditorSecretKey_{effectiveGameId}", string.Empty);
                if (!string.IsNullOrWhiteSpace(perGameSecret))
                {
                    return perGameSecret.Trim();
                }
            }

            var androidSecret = EditorPrefs.GetString("AutoBuilder_Android_PentaSecretKey", string.Empty);
            if (!string.IsNullOrWhiteSpace(androidSecret))
            {
                return androidSecret.Trim();
            }

            var webGlSecret = EditorPrefs.GetString("AutoBuilder_WebGL_PentaSecretKey", string.Empty);
            return webGlSecret?.Trim() ?? string.Empty;
        }

        private static SerializedObject GetPentaSettingsSerializedObject()
        {
            var resourceAsset = Resources.Load("PentaSettings");
            if (resourceAsset != null)
            {
                return new SerializedObject(resourceAsset);
            }

            var guids = AssetDatabase.FindAssets("PentaSettings t:ScriptableObject");
            if (guids == null || guids.Length == 0)
            {
                return null;
            }

            var assetPath = AssetDatabase.GUIDToAssetPath(guids[0]);
            var loadedAsset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
            return loadedAsset != null ? new SerializedObject(loadedAsset) : null;
        }
    }
}
