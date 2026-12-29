using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AutoBuilder.Editor
{
    public class WebGlPlatformBuilder : IPlatformBuilder
    {
        private WebGlBuildConfigSO _config;
        private AutoBuilderContext _context;
        private bool _showCompressionComparison;

        public TargetPlatform Platform => TargetPlatform.WebGL;
        public BuildTarget Target => BuildTarget.WebGL;
        public BuildTargetGroup TargetGroup => BuildTargetGroup.WebGL;
        public string DisplayName => "WebGL";
        public bool IsHostSupported => true;
        public string HostUnsupportedReason => "";

        public void Initialize(AutoBuilderContext context)
        {
            _context = context;
            LoadOrCreateConfig();
        }

        public void DrawSettingsGUI()
        {
            if (_config == null)
            {
                LoadOrCreateConfig();
            }

            EditorGUILayout.LabelField("WebGL Build Options", EditorStyles.boldLabel);

            _config.CompressionFormat = (WebGLCompressionFormat)EditorGUILayout.EnumPopup("Compression Format", _config.CompressionFormat);
            DrawCompressionFormatInfo(_config.CompressionFormat);
            _config.TemplateName = EditorGUILayout.TextField("WebGL Template", _config.TemplateName);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Penta Studio WebGL Integration (HTTPS Upload)", EditorStyles.boldLabel);
            _config.EnablePentaDeployment = EditorGUILayout.Toggle("Deploy to Penta", _config.EnablePentaDeployment);

            if (_config.EnablePentaDeployment)
            {
                _config.PentaServerUrl = EditorGUILayout.TextField("Penta Server URL", _config.PentaServerUrl);
                _config.PentaGameSlug = EditorGUILayout.TextField("Game Slug", _config.PentaGameSlug);
                _config.PentaSecretKey = EditorGUILayout.PasswordField("Editor Secret Key", _config.PentaSecretKey);
                _config.PentaAspectRatio = EditorGUILayout.TextField("Aspect Ratio", _config.PentaAspectRatio);

                if (string.IsNullOrEmpty(_config.GetEffectiveSecretKey()))
                {
                    EditorGUILayout.HelpBox("Paste 'EDITOR / SERVER SECRET KEY (X-PENTA-SECRET-KEY)' from Penta Project Settings.", MessageType.Info);
                }

                EditorGUILayout.Space(4);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Deploy Last Build to Penta", GUILayout.Height(28)))
                {
                    var folder = GetLastBuildFolder();
                    if (Directory.Exists(folder))
                    {
                        _ = PentaDeployer.DeployToPentaAsync(folder, _config, _context.BaseName, _context.Version);
                    }
                    else
                    {
                        EditorUtility.DisplayDialog("Error", $"Build folder not found: {folder}", "OK");
                    }
                }

                if (GUILayout.Button("Open Penta Web Player", GUILayout.Height(28)))
                {
                    var effectiveServerUrl = _config.GetEffectiveServerUrl();
                    var effectiveSlug = _config.GetEffectiveGameSlug();
                    Application.OpenURL($"{effectiveServerUrl}/games/{effectiveSlug}/webgl");
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Local Test Server (Embedded)", EditorStyles.boldLabel);
            _config.AutoStartLocalServer = EditorGUILayout.Toggle("Auto Start Local Server", _config.AutoStartLocalServer);
            _config.LocalServerPort = EditorGUILayout.IntField("Local Server Port", _config.LocalServerPort);

            EditorGUILayout.BeginHorizontal();
            if (WebGlLocalServer.IsRunning)
            {
                GUI.backgroundColor = new Color(1f, 0.4f, 0.4f);
                if (GUILayout.Button("Stop Local Server", GUILayout.Height(26)))
                {
                    WebGlLocalServer.StopServer();
                }
                GUI.backgroundColor = Color.white;

                if (GUILayout.Button("Open in Browser", GUILayout.Height(26)))
                {
                    Application.OpenURL($"http://localhost:{WebGlLocalServer.CurrentPort}/index.html");
                }
            }
            else
            {
                GUI.backgroundColor = new Color(0.3f, 0.8f, 1f);
                if (GUILayout.Button("Start Server on Last Build", GUILayout.Height(26)))
                {
                    var folder = GetLastBuildFolder();
                    if (Directory.Exists(folder))
                    {
                        WebGlLocalServer.StartServer(folder, _config.LocalServerPort);
                    }
                    else
                    {
                        EditorUtility.DisplayDialog("Error", $"Build folder not found: {folder}", "OK");
                    }
                }
                GUI.backgroundColor = Color.white;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Version & Output Info", EditorStyles.boldLabel);
            EditorGUI.BeginDisabledGroup(true);
            if (_context?.VersionData != null)
            {
                EditorGUILayout.TextField("Last WebGL Version", _context.VersionData.lastWebGlVersion);
            }
            EditorGUI.EndDisabledGroup();

            EditorGUILayout.Space();
            if (GUILayout.Button("Open WebGL Builds Folder", GUILayout.Height(28)))
            {
                var folder = Path.Combine(_context.OutputDirectory, "WebGL");
                if (Directory.Exists(folder))
                {
                    EditorUtility.RevealInFinder(folder);
                }
            }
        }

        private void DrawCompressionFormatInfo(WebGLCompressionFormat format)
        {
            EditorGUILayout.HelpBox(GetCompressionSummary(format), MessageType.Info);

            _showCompressionComparison = EditorGUILayout.Foldout(
                _showCompressionComparison,
                "Compare All Compression Formats (Pros & Cons)",
                true);

            if (!_showCompressionComparison)
            {
                return;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            DrawFormatComparisonEntry(
                "Brotli",
                "Modern high-ratio compression (.br).",
                "Smallest build size, fastest player download.",
                "Slowest build time, requires HTTPS & Content-Encoding: br header.",
                "Production / release builds (e.g. Penta HTTPS).",
                format == WebGLCompressionFormat.Brotli);

            EditorGUILayout.Space(4);

            DrawFormatComparisonEntry(
                "Gzip",
                "Standard widely-supported compression (.gz).",
                "Faster builds than Brotli, broad HTTP/HTTPS server support.",
                "Larger than Brotli (~15-25%), requires Content-Encoding: gzip header.",
                "Balanced builds, staging, or hosts without Brotli.",
                format == WebGLCompressionFormat.Gzip);

            EditorGUILayout.Space(4);

            DrawFormatComparisonEntry(
                "Disabled",
                "No compression applied to build files.",
                "Fastest build time, no server header configuration needed.",
                "Largest download size, slowest initial load for players.",
                "Fast local iteration and quick debugging.",
                format == WebGLCompressionFormat.Disabled);

            EditorGUILayout.EndVertical();
        }

        private static string GetCompressionSummary(WebGLCompressionFormat format)
        {
            switch (format)
            {
                case WebGLCompressionFormat.Brotli:
                    return "Brotli (.br) - Highest compression ratio.\n+ Pros: Smallest build size and fastest download for players.\n- Cons: Slowest build time; requires HTTPS and server 'Content-Encoding: br' support (or Decompression Fallback).";
                case WebGLCompressionFormat.Gzip:
                    return "Gzip (.gz) - Standard web compression.\n+ Pros: Faster build time than Brotli; widely supported over HTTP and HTTPS.\n- Cons: ~15-25% larger than Brotli; requires server 'Content-Encoding: gzip' support (or Decompression Fallback).";
                case WebGLCompressionFormat.Disabled:
                    return "Disabled (Uncompressed) - Raw build output.\n+ Pros: Fastest build time; works on any static host with zero server header setup.\n- Cons: Largest file size and slowest download/load time for players.";
                default:
                    return string.Empty;
            }
        }

        private static void DrawFormatComparisonEntry(string title, string summary, string pros, string cons, string bestFor, bool isSelected)
        {
            EditorGUILayout.LabelField(isSelected ? $"{title} (Selected)" : title, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(summary, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField($"Pros: {pros}", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField($"Cons: {cons}", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField($"Best for: {bestFor}", EditorStyles.wordWrappedMiniLabel);
        }

        public void PreBuild(AutoBuilderContext context)
        {
            _context = context;
            SaveSettings();

            EnsurePentaWebGLTemplateInstalled();

            ScriptingDefinesManager.ApplyCommonDefines(TargetGroup, context.EnableCheats, context.DisableRemoteData, "WEBGL_BUILD");

            PlayerSettings.WebGL.compressionFormat = _config.CompressionFormat;
            if (!string.IsNullOrEmpty(_config.TemplateName))
            {
                PlayerSettings.WebGL.template = _config.TemplateName;
            }
        }

        private static void EnsurePentaWebGLTemplateInstalled()
        {
            try
            {
                var targetDir = Path.Combine(Application.dataPath, "WebGLTemplates", "PentaWebGL");
                if (Directory.Exists(targetDir) && File.Exists(Path.Combine(targetDir, "index.html")))
                {
                    return;
                }

                var packageSource = Path.Combine(Application.dataPath, "..", "Packages", "com.tmn.core", "AutoBuilder", "WebGLTemplates", "PentaWebGL");
                if (!Directory.Exists(packageSource))
                {
                    packageSource = Path.Combine("C:", "UnityWorks", "TMN", "TMNCore", "AutoBuilder", "WebGLTemplates", "PentaWebGL");
                }

                if (Directory.Exists(packageSource))
                {
                    Directory.CreateDirectory(targetDir);
                    ProcessRunner.CopyDirectory(packageSource, targetDir);
                    foreach (var metaFile in Directory.GetFiles(targetDir, "*.meta", SearchOption.AllDirectories))
                    {
                        File.Delete(metaFile);
                    }
                    AssetDatabase.Refresh();
                    Debug.Log("[AutoBuilder] Automatically installed PentaWebGL template to Assets/WebGLTemplates/PentaWebGL.");
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[AutoBuilder] Could not auto-install PentaWebGL template: {ex.Message}");
            }
        }

        public BuildPlayerOptions ConfigureBuild(AutoBuilderContext context)
        {
            _context = context;

            var folder = ResolveOutputFolder(context);
            if (Directory.Exists(folder))
            {
                ProcessRunner.DeleteDirectoryWithRetries(folder);
            }

            Directory.CreateDirectory(folder);

            return new BuildPlayerOptions
            {
                scenes = context.GetBuildScenes(),
                locationPathName = folder,
                target = Target,
                options = BuildOptions.None
            };
        }

        public void PostBuild(AutoBuilderContext context, BuildReport report)
        {
            _context = context;

            if (report.summary.result != BuildResult.Succeeded)
            {
                return;
            }

            if (context.VersionData != null)
            {
                context.VersionData.lastWebGlVersion = context.Version;
                EditorUtility.SetDirty(context.VersionData);
                AssetDatabase.SaveAssets();
            }

            var folder = ResolveOutputFolder(context);

            if (!context.SkipDeploy && _config.EnablePentaDeployment)
            {
                if (Application.isBatchMode)
                {
                    var deployed = PentaDeployer.DeployToPentaAsync(folder, _config, context.BaseName, context.Version).GetAwaiter().GetResult();
                    if (!deployed)
                    {
                        throw new System.InvalidOperationException("[AutoBuilder WebGL] Penta deployment failed in batch mode.");
                    }
                }
                else
                {
                    _ = PentaDeployer.DeployToPentaAsync(folder, _config, context.BaseName, context.Version);
                }
            }

            if (!Application.isBatchMode)
            {
                if (_config.AutoStartLocalServer && Directory.Exists(folder))
                {
                    WebGlLocalServer.StartServer(folder, _config.LocalServerPort);
                }

                if (Directory.Exists(folder))
                {
                    EditorUtility.RevealInFinder(folder);
                }
            }
        }

        private static string ResolveOutputFolder(AutoBuilderContext context)
        {
            if (!string.IsNullOrWhiteSpace(context.CustomOutputPath))
            {
                return Path.GetFullPath(context.CustomOutputPath.Trim());
            }

            return Path.Combine(context.OutputDirectory, "WebGL", $"{context.CleanName}_v{context.Version}");
        }

        public void SaveSettings()
        {
            if (_config != null)
            {
                EditorUtility.SetDirty(_config);
                AssetDatabase.SaveAssets();
            }
        }

        public void LoadSettings()
        {
            LoadOrCreateConfig();
        }

        private string GetLastBuildFolder()
        {
            return Path.Combine(_context.OutputDirectory, "WebGL", $"{_context.CleanName}_v{_context.Version}");
        }

        private void LoadOrCreateConfig()
        {
            var guids = AssetDatabase.FindAssets("t:WebGlBuildConfigSO");
            if (guids.Length > 0)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[0]);
                _config = AssetDatabase.LoadAssetAtPath<WebGlBuildConfigSO>(path);
            }

            if (_config == null)
            {
                var folder = "Assets/_GAME/Data";
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                var assetPath = Path.Combine(folder, "WebGlConfigSO.asset");
                _config = ScriptableObject.CreateInstance<WebGlBuildConfigSO>();
                AssetDatabase.CreateAsset(_config, assetPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
        }
    }
}
