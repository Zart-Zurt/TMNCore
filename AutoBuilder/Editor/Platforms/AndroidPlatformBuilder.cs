using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AutoBuilder.Editor
{
    public class AndroidPlatformBuilder : IPlatformBuilder
    {
        private AndroidBuildConfigSO _config;
        private AutoBuilderContext _context;
        private PentaKeystoreStatusResult _pentaStatus;
        private bool _isKeystoreOperationBusy;
        private string _keystoreFeedbackMessage = string.Empty;
        private MessageType _keystoreFeedbackType = MessageType.Info;

        public TargetPlatform Platform => TargetPlatform.Android;
        public BuildTarget Target => BuildTarget.Android;
        public BuildTargetGroup TargetGroup => BuildTargetGroup.Android;
        public string DisplayName => "Android";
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

            EditorGUILayout.LabelField("Android Build Options", EditorStyles.boldLabel);

            var currentAppId = string.IsNullOrEmpty(_config.ApplicationIdentifier)
                ? PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android)
                : _config.ApplicationIdentifier;
            _config.ApplicationIdentifier = EditorGUILayout.TextField("Package Name (App ID)", currentAppId);
            _config.BuildAppBundle = EditorGUILayout.Toggle("Build App Bundle (.aab)", _config.BuildAppBundle);
            _config.TargetArchitectures = (AndroidArchitecture)EditorGUILayout.EnumPopup("Target Architecture", _config.TargetArchitectures);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Keystore & Signing", EditorStyles.boldLabel);
            _config.UsePentaKeystore = EditorGUILayout.Toggle("Use Penta Keystore Vault", _config.UsePentaKeystore);

            if (_config.UsePentaKeystore)
            {
                DrawPentaKeystoreVaultGUI();
            }
            else
            {
                DrawManualKeystoreGUI();
            }

            DrawPlayerSettingsSigningSummary();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Device Deployment", EditorStyles.boldLabel);
            _config.AutoInstallViaAdb = EditorGUILayout.Toggle("Auto Install via ADB (APK)", _config.AutoInstallViaAdb);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Version & Bundle Info", EditorStyles.boldLabel);
            EditorGUI.BeginDisabledGroup(true);
            if (_context?.VersionData != null)
            {
                EditorGUILayout.IntField("Bundle Version Code", _context.VersionData.androidBundleVersionCode);
                EditorGUILayout.TextField("Last Android Version", _context.VersionData.lastAndroidVersion);
            }
            EditorGUI.EndDisabledGroup();

            EditorGUILayout.Space();
            if (GUILayout.Button("Open Android Build Folder", GUILayout.Height(28)))
            {
                var folder = Path.Combine(_context.OutputDirectory, "Android");
                if (Directory.Exists(folder))
                {
                    EditorUtility.RevealInFinder(folder);
                }
            }
        }

        public void PreBuild(AutoBuilderContext context)
        {
            _context = context;
            SaveSettings();

            ScriptingDefinesManager.ApplyCommonDefines(TargetGroup, context.EnableCheats, context.DisableRemoteData, "ANDROID_BUILD");

            var effectiveAppId = !string.IsNullOrWhiteSpace(context.AndroidApplicationIdentifierOverride)
                ? context.AndroidApplicationIdentifierOverride.Trim()
                : _config.ApplicationIdentifier?.Trim();

            if (!string.IsNullOrEmpty(effectiveAppId))
            {
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, effectiveAppId);
            }

            if (!string.IsNullOrEmpty(context.Version))
            {
                PlayerSettings.bundleVersion = context.Version;
            }

            var effectiveAppBundle = context.AndroidBuildAppBundleOverride ?? _config.BuildAppBundle;
            EditorUserBuildSettings.buildAppBundle = effectiveAppBundle;
            PlayerSettings.Android.targetArchitectures = _config.TargetArchitectures;

            var hasCliKeystoreOverride = !string.IsNullOrWhiteSpace(context.AndroidKeystorePathOverride);
            if (effectiveAppBundle && _config.UsePentaKeystore && !hasCliKeystoreOverride)
            {
                EnsurePentaKeystoreReadyForBuild();
            }

            var useCustomKeystore = hasCliKeystoreOverride || _config.UseCustomKeystore || (_config.UsePentaKeystore && effectiveAppBundle);
            if (effectiveAppBundle && !useCustomKeystore)
            {
                throw new InvalidOperationException("[AutoBuilder Android] AAB builds require a release keystore. Configure Penta Keystore Vault or Custom Keystore before building.");
            }

            if (useCustomKeystore)
            {
                var rawKeystorePath = !string.IsNullOrWhiteSpace(context.AndroidKeystorePathOverride)
                    ? context.AndroidKeystorePathOverride.Trim()
                    : _config.KeystorePath?.Trim();

                var resolvedKeystorePath = ResolveKeystorePath(rawKeystorePath);
                if (string.IsNullOrEmpty(resolvedKeystorePath) || !File.Exists(resolvedKeystorePath))
                {
                    throw new FileNotFoundException($"[AutoBuilder Android] Keystore file not found: {rawKeystorePath}");
                }

                var keystorePassword = !string.IsNullOrEmpty(context.AndroidKeystorePasswordOverride)
                    ? context.AndroidKeystorePasswordOverride
                    : _config.KeystorePassword;
                var keyAlias = !string.IsNullOrEmpty(context.AndroidKeyAliasOverride)
                    ? context.AndroidKeyAliasOverride
                    : _config.KeyAlias;
                var keyPassword = !string.IsNullOrEmpty(context.AndroidKeyPasswordOverride)
                    ? context.AndroidKeyPasswordOverride
                    : _config.KeyPassword;

                if (string.IsNullOrEmpty(keystorePassword) || string.IsNullOrEmpty(keyAlias) || string.IsNullOrEmpty(keyPassword))
                {
                    throw new InvalidOperationException("[AutoBuilder Android] Custom keystore is enabled, but keystore password, key alias, or key password is missing.");
                }

                PlayerSettings.Android.useCustomKeystore = true;
                PlayerSettings.Android.keystoreName = resolvedKeystorePath;
                PlayerSettings.Android.keystorePass = keystorePassword;
                PlayerSettings.Android.keyaliasName = keyAlias;
                PlayerSettings.Android.keyaliasPass = keyPassword;
            }
            else
            {
                PlayerSettings.Android.useCustomKeystore = false;
            }

            if (context.VersionData != null)
            {
                if (context.AndroidBundleVersionCodeOverride.HasValue)
                {
                    context.VersionData.androidBundleVersionCode = context.AndroidBundleVersionCodeOverride.Value;
                }
                else if (context.IncrementAndroidVersionCode)
                {
                    context.VersionData.androidBundleVersionCode++;
                }

                PlayerSettings.Android.bundleVersionCode = context.VersionData.androidBundleVersionCode;
                EditorUtility.SetDirty(context.VersionData);
                AssetDatabase.SaveAssets();
            }
            else if (context.AndroidBundleVersionCodeOverride.HasValue)
            {
                PlayerSettings.Android.bundleVersionCode = context.AndroidBundleVersionCodeOverride.Value;
            }
        }

        public BuildPlayerOptions ConfigureBuild(AutoBuilderContext context)
        {
            _context = context;

            var fullPath = ResolveOutputPath(context);
            var folder = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }

            if (File.Exists(fullPath))
            {
                ProcessRunner.DeleteFileWithRetries(fullPath);
            }

            return new BuildPlayerOptions
            {
                scenes = context.GetBuildScenes(),
                locationPathName = fullPath,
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
                context.VersionData.lastAndroidVersion = context.Version;
                EditorUtility.SetDirty(context.VersionData);
                AssetDatabase.SaveAssets();
            }

            var effectiveAppBundle = context.AndroidBuildAppBundleOverride ?? _config.BuildAppBundle;
            var fullPath = ResolveOutputPath(context);

            if (!Application.isBatchMode && context.AllowAdbInstall && !effectiveAppBundle && _config.AutoInstallViaAdb && File.Exists(fullPath))
            {
                Debug.Log($"[AutoBuilder Android] Attempting ADB install for: {fullPath}");
                var code = ProcessRunner.Run("adb", $"install -r \"{fullPath}\"");
                if (code == 0)
                {
                    Debug.Log("[AutoBuilder Android] ADB install completed successfully.");
                }
                else
                {
                    Debug.LogWarning("[AutoBuilder Android] ADB install failed or ADB is not in system PATH.");
                }
            }

            if (!Application.isBatchMode && File.Exists(fullPath))
            {
                EditorUtility.RevealInFinder(fullPath);
            }
        }

        private string ResolveOutputPath(AutoBuilderContext context)
        {
            var effectiveAppBundle = context.AndroidBuildAppBundleOverride ?? _config.BuildAppBundle;
            var extension = effectiveAppBundle ? "aab" : "apk";
            var defaultFileName = $"{context.CleanName}_v{context.Version}.{extension}";

            if (!string.IsNullOrWhiteSpace(context.CustomOutputPath))
            {
                var customPath = Path.GetFullPath(context.CustomOutputPath.Trim());
                if (customPath.EndsWith(".aab", StringComparison.OrdinalIgnoreCase) ||
                    customPath.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                {
                    return customPath;
                }

                return Path.Combine(customPath, defaultFileName);
            }

            var folder = Path.Combine(context.OutputDirectory, "Android");
            return Path.Combine(folder, defaultFileName);
        }

        private void DrawPentaKeystoreVaultGUI()
        {
            var effectiveServerUrl = _config.GetEffectivePentaServerUrl();
            var effectiveSlug = _config.GetEffectivePentaGameSlug();

            _config.PentaServerUrl = EditorGUILayout.TextField("Penta Server URL (Optional)", _config.PentaServerUrl);
            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.TextField("Effective Server URL", effectiveServerUrl);
            EditorGUI.EndDisabledGroup();

            _config.PentaGameSlug = EditorGUILayout.TextField("Game Slug (Optional)", _config.PentaGameSlug);
            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.TextField("Effective Game Slug", effectiveSlug);
            EditorGUI.EndDisabledGroup();

            var currentSecret = _config.GetEffectivePentaSecretKey();
            var updatedSecret = EditorGUILayout.PasswordField("Editor Secret Key", currentSecret);
            if (updatedSecret != currentSecret)
            {
                _config.PentaSecretKey = updatedSecret;
            }

            EditorGUILayout.Space(4);
            if (_pentaStatus == null)
            {
                EditorGUILayout.HelpBox("Status: Not Checked. Click 'Check Penta Status' to verify whether a release keystore is locked on Penta for this game.", MessageType.None);
            }
            else if (!_pentaStatus.RequestSucceeded)
            {
                EditorGUILayout.HelpBox($"Status Check Failed: {_pentaStatus.ErrorMessage}", MessageType.Error);
            }
            else if (_pentaStatus.Exists && _pentaStatus.Metadata != null)
            {
                var meta = _pentaStatus.Metadata;
                EditorGUILayout.HelpBox(
                    $"Status: Locked on Penta (Write-Once)\n" +
                    $"File: {meta.fileName} | Alias: {meta.keyAlias}\n" +
                    $"Cert SHA-256: {meta.certSha256}\n" +
                    $"File SHA-256: {meta.fileSha256}",
                    MessageType.Info);
            }
            else
            {
                EditorGUILayout.HelpBox("Status: Not Registered on Penta. You can safely generate a new release keystore and lock it on Penta.", MessageType.Warning);
            }

            if (!string.IsNullOrEmpty(_keystoreFeedbackMessage))
            {
                EditorGUILayout.HelpBox(_keystoreFeedbackMessage, _keystoreFeedbackType);
            }

            EditorGUI.BeginDisabledGroup(_isKeystoreOperationBusy);
            if (GUILayout.Button(_isKeystoreOperationBusy ? "Working..." : "Check Penta Status", GUILayout.Height(26)))
            {
                RunCheckPentaStatus(effectiveServerUrl, effectiveSlug, _config.GetEffectivePentaSecretKey());
            }

            if (_pentaStatus != null && _pentaStatus.RequestSucceeded)
            {
                if (_pentaStatus.Exists)
                {
                    GUI.backgroundColor = new Color(0.45f, 0.9f, 0.55f);
                    if (GUILayout.Button("Get Keystore & Apply to PlayerSettings", GUILayout.Height(30)))
                    {
                        RunFetchAndApply(effectiveServerUrl, effectiveSlug, _config.GetEffectivePentaSecretKey());
                    }
                    GUI.backgroundColor = Color.white;

                    EditorGUILayout.HelpBox("Generate is permanently disabled because a release keystore is already locked on Penta for this game.", MessageType.None);
                }
                else
                {
                    GUI.backgroundColor = new Color(1f, 0.78f, 0.35f);
                    if (GUILayout.Button("Generate Keystore & Lock on Penta", GUILayout.Height(30)))
                    {
                        var confirmed = EditorUtility.DisplayDialog(
                            "Confirm Permanent Keystore Generation",
                            $"This will generate a new PKCS12 RSA-2048 Android release keystore for '{effectiveSlug}' and permanently lock it in Penta Vault.\n\nOnce created, it cannot be overwritten or deleted. Continue?",
                            "Generate & Lock Permanently",
                            "Cancel");

                        if (confirmed)
                        {
                            RunGenerateAndUpload(effectiveServerUrl, effectiveSlug, _config.GetEffectivePentaSecretKey());
                        }
                    }
                    GUI.backgroundColor = Color.white;
                }
            }
            EditorGUI.EndDisabledGroup();
        }

        private void DrawManualKeystoreGUI()
        {
            _config.UseCustomKeystore = EditorGUILayout.Toggle("Use Custom Keystore", _config.UseCustomKeystore);
            if (!_config.UseCustomKeystore)
            {
                return;
            }

            EditorGUILayout.BeginHorizontal();
            _config.KeystorePath = EditorGUILayout.TextField("Keystore Path", _config.KeystorePath);
            if (GUILayout.Button("Browse", GUILayout.Width(70)))
            {
                var selected = EditorUtility.OpenFilePanel("Select Keystore File", "", "keystore,jks");
                if (!string.IsNullOrEmpty(selected))
                {
                    _config.KeystorePath = selected;
                }
            }
            EditorGUILayout.EndHorizontal();

            _config.KeystorePassword = EditorGUILayout.PasswordField("Keystore Password", _config.KeystorePassword);
            _config.KeyAlias = EditorGUILayout.TextField("Key Alias", _config.KeyAlias);
            _config.KeyPassword = EditorGUILayout.PasswordField("Key Password", _config.KeyPassword);
        }

        private void DrawPlayerSettingsSigningSummary()
        {
            EditorGUILayout.Space(4);
            var hasPasswords = !string.IsNullOrEmpty(PlayerSettings.Android.keystorePass) &&
                               !string.IsNullOrEmpty(PlayerSettings.Android.keyaliasPass);
            EditorGUILayout.LabelField("Active PlayerSettings Signing", EditorStyles.miniBoldLabel);
            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.Toggle("Use Custom Keystore", PlayerSettings.Android.useCustomKeystore);
            EditorGUILayout.TextField("Keystore Name", PlayerSettings.Android.keystoreName);
            EditorGUILayout.TextField("Key Alias", PlayerSettings.Android.keyaliasName);
            EditorGUILayout.Toggle("Session Passwords Loaded", hasPasswords);
            EditorGUI.EndDisabledGroup();
        }

        private async void RunCheckPentaStatus(string serverUrl, string gameSlug, string secretKey)
        {
            _isKeystoreOperationBusy = true;
            _keystoreFeedbackMessage = string.Empty;
            RequestRepaint();

            try
            {
                _pentaStatus = await PentaAndroidKeystoreClient.CheckStatusAsync(serverUrl, gameSlug, secretKey);
                if (!_pentaStatus.RequestSucceeded)
                {
                    _keystoreFeedbackMessage = _pentaStatus.ErrorMessage;
                    _keystoreFeedbackType = MessageType.Error;
                }
            }
            catch (Exception ex)
            {
                _keystoreFeedbackMessage = ex.Message;
                _keystoreFeedbackType = MessageType.Error;
            }
            finally
            {
                _isKeystoreOperationBusy = false;
                RequestRepaint();
            }
        }

        private async void RunFetchAndApply(string serverUrl, string gameSlug, string secretKey)
        {
            _isKeystoreOperationBusy = true;
            _keystoreFeedbackMessage = string.Empty;
            RequestRepaint();

            try
            {
                var result = await PentaAndroidKeystoreClient.FetchAndApplyAsync(serverUrl, gameSlug, secretKey, _config);
                if (result.Succeeded)
                {
                    _keystoreFeedbackMessage = $"Keystore synced and applied to PlayerSettings.\nLocal Path: {result.LocalPath}";
                    _keystoreFeedbackType = MessageType.Info;
                }
                else
                {
                    _keystoreFeedbackMessage = result.ErrorMessage;
                    _keystoreFeedbackType = MessageType.Error;
                }
            }
            catch (Exception ex)
            {
                _keystoreFeedbackMessage = ex.Message;
                _keystoreFeedbackType = MessageType.Error;
            }
            finally
            {
                _isKeystoreOperationBusy = false;
                RequestRepaint();
            }
        }

        private async void RunGenerateAndUpload(string serverUrl, string gameSlug, string secretKey)
        {
            _isKeystoreOperationBusy = true;
            _keystoreFeedbackMessage = string.Empty;
            RequestRepaint();

            try
            {
                var displayName = string.IsNullOrWhiteSpace(Application.productName) ? gameSlug : Application.productName;
                var result = await PentaAndroidKeystoreClient.GenerateAndUploadAsync(serverUrl, gameSlug, secretKey, displayName, _config);
                if (result.Succeeded)
                {
                    _pentaStatus = new PentaKeystoreStatusResult
                    {
                        RequestSucceeded = true,
                        StatusCode = result.StatusCode,
                        Exists = true,
                        GameSlug = gameSlug,
                        Metadata = result.Metadata
                    };
                    _keystoreFeedbackMessage = $"New keystore generated, permanently locked on Penta, and applied to PlayerSettings.\nLocal Path: {result.LocalPath}\nCert SHA-256: {result.Metadata?.certSha256}";
                    _keystoreFeedbackType = MessageType.Info;
                }
                else
                {
                    _keystoreFeedbackMessage = result.ErrorMessage;
                    _keystoreFeedbackType = MessageType.Error;
                }
            }
            catch (Exception ex)
            {
                _keystoreFeedbackMessage = ex.Message;
                _keystoreFeedbackType = MessageType.Error;
            }
            finally
            {
                _isKeystoreOperationBusy = false;
                RequestRepaint();
            }
        }

        private void EnsurePentaKeystoreReadyForBuild()
        {
            var localPath = ResolveKeystorePath(_config.KeystorePath?.Trim());
            var hasCredentials = !string.IsNullOrEmpty(_config.KeystorePassword) &&
                                 !string.IsNullOrEmpty(_config.KeyAlias) &&
                                 !string.IsNullOrEmpty(_config.KeyPassword);

            var localFileValid = !string.IsNullOrEmpty(localPath) && File.Exists(localPath);
            if (localFileValid && hasCredentials && !string.IsNullOrWhiteSpace(_config.LastSyncedKeystoreSha256))
            {
                var localSha = AndroidKeytoolRunner.ComputeFileSha256(localPath);
                if (!string.Equals(localSha, _config.LastSyncedKeystoreSha256, StringComparison.OrdinalIgnoreCase))
                {
                    localFileValid = false;
                }
            }

            if (localFileValid && hasCredentials)
            {
                return;
            }

            var serverUrl = _config.GetEffectivePentaServerUrl();
            var gameSlug = _config.GetEffectivePentaGameSlug();
            var secretKey = _config.GetEffectivePentaSecretKey();

            Debug.Log("[AutoBuilder Android] Local keystore is missing, incomplete, or mismatched. Fetching canonical keystore from Penta Vault...");
            var fetchResult = PentaAndroidKeystoreClient.FetchAndApplySync(serverUrl, gameSlug, secretKey, _config);
            if (!fetchResult.Succeeded)
            {
                throw new InvalidOperationException($"[AutoBuilder Android] Cannot build AAB without a valid Penta Vault keystore: {fetchResult.ErrorMessage}");
            }
        }

        private static void RequestRepaint()
        {
            if (EditorWindow.focusedWindow != null)
            {
                EditorWindow.focusedWindow.Repaint();
            }
        }

        private static string ResolveKeystorePath(string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                return string.Empty;
            }

            if (Path.IsPathRooted(rawPath))
            {
                return Path.GetFullPath(rawPath);
            }

            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return Path.GetFullPath(Path.Combine(projectRoot, rawPath));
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

        private void LoadOrCreateConfig()
        {
            var guids = AssetDatabase.FindAssets("t:AndroidBuildConfigSO");
            if (guids.Length > 0)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[0]);
                _config = AssetDatabase.LoadAssetAtPath<AndroidBuildConfigSO>(path);
            }

            if (_config == null)
            {
                var folder = "Assets/_GAME/Data";
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                var assetPath = Path.Combine(folder, "AndroidConfigSO.asset");
                _config = ScriptableObject.CreateInstance<AndroidBuildConfigSO>();
                AssetDatabase.CreateAsset(_config, assetPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }
        }
    }
}
