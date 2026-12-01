#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using NX10.Contracts;
using NX10.Internal.Encoding;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UIElements;
#if !UNITY_2022_2_OR_NEWER
using UnityEditor.UIElements;
#endif

namespace NX10.Editor
{
    /// <summary>
    /// Branded UI Toolkit configuration window for <see cref="NX10Config"/>
    /// (<c>Assets/NX10/Resources/NX10Config.asset</c>).
    /// Open via <b>Tools -&gt; NX10 SDK -&gt; Configuration</b> or
    /// <b>Window -&gt; NX10 SDK -&gt; Configuration</b>.
    /// </summary>
    public sealed class NX10ConfigWindow : EditorWindow
    {
        private const string PackageEditorRoot = "Packages/com.nx10.unity-sdk/Editor/";
        private const string StylesheetFileName = "NX10ConfigWindow.uss";
        private const string LogoFileName = "nx10_logo.png";
        private const string DismissBannerPrefKey = "NX10.Sdk.DismissSourceControlBanner";
        private const int ConnectionTestTimeoutSeconds = 15;

        private NX10Config _config;
        private NX10Configuration _baseline = new NX10Configuration();
        private NX10Configuration _working = new NX10Configuration();
        private bool _revealKeys;
        private string _targetGitIgnorePath = string.Empty;

        // UI controls
        private Label _assetPathLabel;
        private VisualElement _gitWarningBanner;
        private Label _gitWarningBody;
        private TextField _stagingKeyField;
        private TextField _productionKeyField;
        private Toggle _revealKeysToggle;
        private EnumField _environmentModeField;
        private VisualElement _routingRowsContainer;
        private EnumField _editorEnvField;
        private EnumField _devBuildEnvField;
        private EnumField _releaseBuildEnvField;
        private Toggle _demoModeToggle;
        private EnumField _logLevelField;
        private Toggle _logInReleaseToggle;
        private Button _testStagingButton;
        private Button _testProductionButton;
        private Label _testStatusLabel;
        private Button _saveButton;
        private Button _discardButton;

        // Active non-blocking connection test state
        private UnityWebRequest _activeTestRequest;
        private UnityWebRequestAsyncOperation _activeTestOperation;
        private NX10Environment _activeTestEnvironment;
        private bool _isPollingConnectionTest;

        public static void Open()
        {
            try
            {
                NX10ConfigWindow window = GetWindow<NX10ConfigWindow>();
                window.minSize = new Vector2(420f, 560f);
                window.titleContent = new GUIContent(window.hasUnsavedChanges ? "NX10 Config*" : "NX10 Config");
                window.Show();
                window.Focus();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Failed to open NX10 Configuration Window: " + ex.Message);
            }
        }

        public void CreateGUI()
        {
            try
            {
                saveChangesMessage = "You have unsaved NX10 SDK configuration changes. Save before closing?";
                VisualElement root = rootVisualElement;
                root.Clear();

                StyleSheet styleSheet = LoadEditorAsset<StyleSheet>(StylesheetFileName);
                if (styleSheet != null)
                {
                    root.styleSheets.Add(styleSheet);
                }

                LoadConfigModel();

                ScrollView scroll = new ScrollView(ScrollViewMode.Vertical);
                scroll.AddToClassList("root-scroll");
                root.Add(scroll);

                BuildHeader(scroll);
                BuildGitSafetyBanner(scroll);
                BuildApiKeysCard(scroll);
                BuildEnvironmentRoutingCard(scroll);
                BuildSessionAndLoggingCard(scroll);
                BuildLiveConnectionTestCard(scroll);
                BuildFooter(scroll);

                SyncControlsFromWorkingModel();
                RefreshGitWarningBanner();
                RefreshDirtyState();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Failed to build NX10 Configuration UI: " + ex.Message);
            }
        }

        public override void SaveChanges()
        {
            try
            {
                if (_config == null)
                {
                    _config = NX10ConfigInitializer.GetOrCreateConfigAsset(saveIfCreated: true);
                }

                if (_config != null)
                {
                    Undo.RecordObject(_config, "Save NX10 SDK Configuration");
                    SerializedObject serialized = new SerializedObject(_config);

                    SetEnumProperty(serialized, "_environmentMode", (int)_working.EnvironmentMode);
                    SetEnumProperty(serialized, "_editorEnvironment", (int)_working.EditorEnvironment);
                    SetEnumProperty(serialized, "_developmentBuildEnvironment", (int)_working.DevelopmentBuildEnvironment);
                    SetEnumProperty(serialized, "_releaseBuildEnvironment", (int)_working.ReleaseBuildEnvironment);
                    SetStringProperty(serialized, "_stagingApiKey", TrimOrEmpty(_working.StagingApiKey));
                    SetStringProperty(serialized, "_productionApiKey", TrimOrEmpty(_working.ProductionApiKey));
                    SetBoolProperty(serialized, "_demoMode", _working.DemoMode);
                    SetEnumProperty(serialized, "_developerLogLevel", (int)_working.DeveloperLogLevel);
                    SetBoolProperty(serialized, "_logInReleaseBuilds", _working.LogInReleaseBuilds);

                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(_config);
                    AssetDatabase.SaveAssets();

                    _baseline = _config.ToConfiguration();
                    _working = _baseline.Clone();
                    SyncControlsFromWorkingModel();
                    RefreshDirtyState();
                }

                base.SaveChanges();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Failed to save NX10Config changes: " + ex.Message);
            }
        }

        public override void DiscardChanges()
        {
            try
            {
                if (_config != null)
                {
                    _baseline = _config.ToConfiguration();
                }

                _working = _baseline.Clone();
                SyncControlsFromWorkingModel();
                RefreshDirtyState();
                base.DiscardChanges();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Failed to discard NX10Config changes: " + ex.Message);
            }
        }

        private void OnDisable()
        {
            CancelActiveConnectionTest();
        }

        private void OnDestroy()
        {
            CancelActiveConnectionTest();
        }

        private void LoadConfigModel()
        {
            _config = NX10ConfigInitializer.GetOrCreateConfigAsset(saveIfCreated: true);
            _baseline = _config != null ? _config.ToConfiguration() : new NX10Configuration();
            _working = _baseline.Clone();
        }

        private void BuildHeader(VisualElement parent)
        {
            VisualElement header = new VisualElement();
            header.AddToClassList("header");

            VisualElement headerRow = new VisualElement();
            headerRow.AddToClassList("header-row");

            Texture2D logoTexture = LoadEditorAsset<Texture2D>(LogoFileName);
            if (logoTexture != null)
            {
                Image logo = new Image
                {
                    image = logoTexture,
                    scaleMode = ScaleMode.ScaleToFit
                };
                logo.AddToClassList("header-logo");
                headerRow.Add(logo);
            }

            VisualElement textCol = new VisualElement();
            textCol.AddToClassList("header-text-col");

            Label title = new Label("NX10 SDK");
            title.AddToClassList("header-title");
            textCol.Add(title);

            Label subtitle = new Label("Deployment & Environment Configuration (Assets/NX10/Resources)");
            subtitle.AddToClassList("header-subtitle");
            textCol.Add(subtitle);

            headerRow.Add(textCol);
            header.Add(headerRow);

            VisualElement assetBar = new VisualElement();
            assetBar.AddToClassList("asset-bar");

            string assetPath = _config != null ? AssetDatabase.GetAssetPath(_config) : NX10Config.DefaultAssetPath;
            if (string.IsNullOrEmpty(assetPath))
            {
                assetPath = NX10Config.DefaultAssetPath;
            }

            _assetPathLabel = new Label("Asset: " + assetPath);
            _assetPathLabel.AddToClassList("asset-path-label");
            assetBar.Add(_assetPathLabel);

            Button pingButton = new Button(OnPingAssetClicked)
            {
                text = "Ping Asset"
            };
            pingButton.AddToClassList("ping-button");
            assetBar.Add(pingButton);

            header.Add(assetBar);
            parent.Add(header);
        }

        private void BuildGitSafetyBanner(VisualElement parent)
        {
            _gitWarningBanner = new VisualElement();
            _gitWarningBanner.AddToClassList("info-banner");

            Label title = new Label("Source Control & CI Build Machines");
            title.AddToClassList("info-title");
            _gitWarningBanner.Add(title);

            _gitWarningBody = new Label(
                "Private repos can commit NX10Config.asset directly (or commit it with blank keys to share routing settings). "
                + "For CI / build machines, set NX10_STAGING_API_KEY and NX10_PRODUCTION_API_KEY (or pass -nx10StagingKey / -nx10ProductionKey) "
                + "— NX10 SDK automatically bakes them into player builds and cleans up afterwards.");
            _gitWarningBody.AddToClassList("info-body");
            _gitWarningBanner.Add(_gitWarningBody);

            VisualElement buttonRow = new VisualElement();
            buttonRow.AddToClassList("banner-button-row");

            Button fixButton = new Button(OnAddToGitIgnoreClicked)
            {
                text = "Add **/NX10Config.asset to .gitignore"
            };
            fixButton.AddToClassList("info-primary-button");
            buttonRow.Add(fixButton);

            Button dismissButton = new Button(OnDismissSourceControlBannerClicked)
            {
                text = "Dismiss (Keep in Git)"
            };
            dismissButton.AddToClassList("info-dismiss-button");
            buttonRow.Add(dismissButton);

            _gitWarningBanner.Add(buttonRow);
            parent.Add(_gitWarningBanner);
        }

        private void BuildApiKeysCard(VisualElement parent)
        {
            VisualElement card = CreateCard(parent, "API KEYS");

            _stagingKeyField = new TextField("Staging Key")
            {
                isPasswordField = !_revealKeys
            };
            _stagingKeyField.AddToClassList("api-field");
            _stagingKeyField.RegisterValueChangedCallback(evt =>
            {
                try
                {
                    _working.StagingApiKey = evt.newValue ?? string.Empty;
                    RefreshDirtyState();
                }
                catch { }
            });
            card.Add(_stagingKeyField);

            _productionKeyField = new TextField("Production Key")
            {
                isPasswordField = !_revealKeys
            };
            _productionKeyField.AddToClassList("api-field");
            _productionKeyField.RegisterValueChangedCallback(evt =>
            {
                try
                {
                    _working.ProductionApiKey = evt.newValue ?? string.Empty;
                    RefreshDirtyState();
                }
                catch { }
            });
            card.Add(_productionKeyField);

            _revealKeysToggle = new Toggle("Show API Keys")
            {
                value = _revealKeys
            };
            _revealKeysToggle.RegisterValueChangedCallback(evt =>
            {
                try
                {
                    _revealKeys = evt.newValue;
                    _stagingKeyField.isPasswordField = !_revealKeys;
                    _productionKeyField.isPasswordField = !_revealKeys;
                }
                catch { }
            });
            card.Add(_revealKeysToggle);

            Label envHint = new Label(
                "Leave blank to fall back to environment variables ("
                + NX10Configuration.StagingApiKeyEnvVar + ", "
                + NX10Configuration.ProductionApiKeyEnvVar + ", or "
                + NX10Configuration.FallbackApiKeyEnvVar
                + "). On CI build machines, those env vars or -nx10StagingKey / -nx10ProductionKey CLI flags are baked into player builds automatically and restored post-build.");
            envHint.AddToClassList("hint-label");
            card.Add(envHint);
        }

        private void BuildEnvironmentRoutingCard(VisualElement parent)
        {
            VisualElement card = CreateCard(parent, "ENVIRONMENT ROUTING");

            _environmentModeField = new EnumField("Environment Mode", _working.EnvironmentMode);
            _environmentModeField.AddToClassList("field-row");
            _environmentModeField.RegisterValueChangedCallback(evt =>
            {
                try
                {
                    if (evt.newValue is NX10EnvironmentMode mode)
                    {
                        _working.EnvironmentMode = mode;
                        RefreshRoutingRowsState();
                        RefreshDirtyState();
                    }
                }
                catch { }
            });
            card.Add(_environmentModeField);

            _routingRowsContainer = new VisualElement();
            card.Add(_routingRowsContainer);

            _editorEnvField = BuildRouteRow(
                _routingRowsContainer,
                "Unity Editor",
                _working.EditorEnvironment,
                val =>
                {
                    _working.EditorEnvironment = val;
                    RefreshDirtyState();
                });

            _devBuildEnvField = BuildRouteRow(
                _routingRowsContainer,
                "Development Builds",
                _working.DevelopmentBuildEnvironment,
                val =>
                {
                    _working.DevelopmentBuildEnvironment = val;
                    RefreshDirtyState();
                });

            _releaseBuildEnvField = BuildRouteRow(
                _routingRowsContainer,
                "Release Builds",
                _working.ReleaseBuildEnvironment,
                val =>
                {
                    _working.ReleaseBuildEnvironment = val;
                    RefreshDirtyState();
                });
        }

        private void BuildSessionAndLoggingCard(VisualElement parent)
        {
            VisualElement card = CreateCard(parent, "SESSION & DEVELOPER LOGGING");

            _demoModeToggle = new Toggle("Demo Mode (send demo=true)");
            _demoModeToggle.AddToClassList("field-row");
            _demoModeToggle.RegisterValueChangedCallback(evt =>
            {
                try
                {
                    _working.DemoMode = evt.newValue;
                    RefreshDirtyState();
                }
                catch { }
            });
            card.Add(_demoModeToggle);

            _logLevelField = new EnumField("Developer Log Level", _working.DeveloperLogLevel);
            _logLevelField.AddToClassList("field-row");
            _logLevelField.RegisterValueChangedCallback(evt =>
            {
                try
                {
                    if (evt.newValue is NX10LogLevel level)
                    {
                        _working.DeveloperLogLevel = level;
                        RefreshDirtyState();
                    }
                }
                catch { }
            });
            card.Add(_logLevelField);

            _logInReleaseToggle = new Toggle("Log In Release Builds");
            _logInReleaseToggle.RegisterValueChangedCallback(evt =>
            {
                try
                {
                    _working.LogInReleaseBuilds = evt.newValue;
                    RefreshDirtyState();
                }
                catch { }
            });
            card.Add(_logInReleaseToggle);
        }

        private void BuildLiveConnectionTestCard(VisualElement parent)
        {
            VisualElement card = CreateCard(parent, "LIVE CONNECTION TEST");

            VisualElement buttonRow = new VisualElement();
            buttonRow.AddToClassList("button-row");

            _testStagingButton = new Button(() => StartConnectionTest(NX10Environment.Staging))
            {
                text = "Test Staging Key"
            };
            _testStagingButton.AddToClassList("secondary-button");
            buttonRow.Add(_testStagingButton);

            _testProductionButton = new Button(() => StartConnectionTest(NX10Environment.Production))
            {
                text = "Test Production Key"
            };
            _testProductionButton.AddToClassList("secondary-button");
            _testProductionButton.AddToClassList("secondary-button-last");
            buttonRow.Add(_testProductionButton);

            card.Add(buttonRow);

            _testStatusLabel = new Label("Verify API keys against the Staging or Production Control Plane (demo=false).");
            _testStatusLabel.AddToClassList("status-label");
            _testStatusLabel.AddToClassList("status-neutral");
            card.Add(_testStatusLabel);
        }

        private void BuildFooter(VisualElement parent)
        {
            VisualElement actionRow = new VisualElement();
            actionRow.AddToClassList("button-row");

            _saveButton = new Button(SaveChanges)
            {
                text = "Save Changes"
            };
            _saveButton.AddToClassList("primary-button");
            actionRow.Add(_saveButton);

            _discardButton = new Button(DiscardChanges)
            {
                text = "Discard"
            };
            _discardButton.AddToClassList("discard-button");
            actionRow.Add(_discardButton);

            parent.Add(actionRow);

            Label versionLabel = new Label("NX10 SDK v" + NX10SDK.SdkVersion);
            versionLabel.AddToClassList("footer");
            parent.Add(versionLabel);
        }

        private static VisualElement CreateCard(VisualElement parent, string titleText)
        {
            VisualElement card = new VisualElement();
            card.AddToClassList("card");

            Label title = new Label(titleText);
            title.AddToClassList("card-title");
            card.Add(title);

            parent.Add(card);
            return card;
        }

        private static EnumField BuildRouteRow(
            VisualElement parent,
            string labelText,
            NX10Environment initialValue,
            Action<NX10Environment> onChanged)
        {
            VisualElement row = new VisualElement();
            row.AddToClassList("route-row");

            Label label = new Label(labelText);
            label.AddToClassList("route-label");
            row.Add(label);

            EnumField field = new EnumField(initialValue);
            field.AddToClassList("route-enum");
            field.RegisterValueChangedCallback(evt =>
            {
                try
                {
                    if (evt.newValue is NX10Environment env && onChanged != null)
                    {
                        onChanged(env);
                    }
                }
                catch { }
            });
            row.Add(field);

            parent.Add(row);
            return field;
        }

        private void SyncControlsFromWorkingModel()
        {
            if (_stagingKeyField != null) _stagingKeyField.SetValueWithoutNotify(_working.StagingApiKey ?? string.Empty);
            if (_productionKeyField != null) _productionKeyField.SetValueWithoutNotify(_working.ProductionApiKey ?? string.Empty);
            if (_environmentModeField != null) _environmentModeField.SetValueWithoutNotify(_working.EnvironmentMode);
            if (_editorEnvField != null) _editorEnvField.SetValueWithoutNotify(_working.EditorEnvironment);
            if (_devBuildEnvField != null) _devBuildEnvField.SetValueWithoutNotify(_working.DevelopmentBuildEnvironment);
            if (_releaseBuildEnvField != null) _releaseBuildEnvField.SetValueWithoutNotify(_working.ReleaseBuildEnvironment);
            if (_demoModeToggle != null) _demoModeToggle.SetValueWithoutNotify(_working.DemoMode);
            if (_logLevelField != null) _logLevelField.SetValueWithoutNotify(_working.DeveloperLogLevel);
            if (_logInReleaseToggle != null) _logInReleaseToggle.SetValueWithoutNotify(_working.LogInReleaseBuilds);

            RefreshRoutingRowsState();
        }

        private void RefreshRoutingRowsState()
        {
            if (_routingRowsContainer == null)
            {
                return;
            }

            bool autoMode = _working.EnvironmentMode == NX10EnvironmentMode.Automatic;
            _routingRowsContainer.SetEnabled(autoMode);
            _routingRowsContainer.EnableInClassList("route-dimmed", !autoMode);
        }

        private bool HasUnsavedChanges()
        {
            return _working.EnvironmentMode != _baseline.EnvironmentMode
                || _working.EditorEnvironment != _baseline.EditorEnvironment
                || _working.DevelopmentBuildEnvironment != _baseline.DevelopmentBuildEnvironment
                || _working.ReleaseBuildEnvironment != _baseline.ReleaseBuildEnvironment
                || !string.Equals(TrimOrEmpty(_working.StagingApiKey), TrimOrEmpty(_baseline.StagingApiKey), StringComparison.Ordinal)
                || !string.Equals(TrimOrEmpty(_working.ProductionApiKey), TrimOrEmpty(_baseline.ProductionApiKey), StringComparison.Ordinal)
                || _working.DemoMode != _baseline.DemoMode
                || _working.DeveloperLogLevel != _baseline.DeveloperLogLevel
                || _working.LogInReleaseBuilds != _baseline.LogInReleaseBuilds;
        }

        private void RefreshDirtyState()
        {
            bool changed = HasUnsavedChanges();
            hasUnsavedChanges = changed;
            titleContent = new GUIContent(changed ? "NX10 Config*" : "NX10 Config");
            if (_saveButton != null) _saveButton.SetEnabled(changed);
            if (_discardButton != null) _discardButton.SetEnabled(changed);
        }

        private void RefreshGitWarningBanner()
        {
            if (_gitWarningBanner == null)
            {
                return;
            }

            try
            {
                if (EditorPrefs.GetBool(DismissBannerPrefKey, false))
                {
                    _gitWarningBanner.style.display = DisplayStyle.None;
                    return;
                }

                string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Directory.GetCurrentDirectory();
                bool isProtected = NX10ConfigGitIgnoreUtility.IsConfigProtectedByGitIgnore(projectRoot, out _targetGitIgnorePath);
                _gitWarningBanner.style.display = isProtected ? DisplayStyle.None : DisplayStyle.Flex;
            }
            catch
            {
                _gitWarningBanner.style.display = DisplayStyle.None;
            }
        }

        private void OnPingAssetClicked()
        {
            try
            {
                if (_config == null)
                {
                    _config = NX10ConfigInitializer.GetOrCreateConfigAsset(saveIfCreated: true);
                }

                if (_config != null)
                {
                    EditorUtility.FocusProjectWindow();
                    Selection.activeObject = _config;
                    EditorGUIUtility.PingObject(_config);

                    if (_assetPathLabel != null)
                    {
                        _assetPathLabel.text = "Asset: " + AssetDatabase.GetAssetPath(_config);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Failed to ping NX10Config asset: " + ex.Message);
            }
        }

        private void OnAddToGitIgnoreClicked()
        {
            try
            {
                if (string.IsNullOrEmpty(_targetGitIgnorePath))
                {
                    string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Directory.GetCurrentDirectory();
                    NX10ConfigGitIgnoreUtility.IsConfigProtectedByGitIgnore(projectRoot, out _targetGitIgnorePath);
                }

                if (NX10ConfigGitIgnoreUtility.EnsureConfigInGitIgnore(_targetGitIgnorePath))
                {
                    RefreshGitWarningBanner();
                }
                else
                {
                    Debug.LogWarning("[NX10 SDK] Could not update .gitignore at: " + _targetGitIgnorePath);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Failed to update .gitignore: " + ex.Message);
            }
        }

        private void OnDismissSourceControlBannerClicked()
        {
            try
            {
                EditorPrefs.SetBool(DismissBannerPrefKey, true);
                RefreshGitWarningBanner();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NX10 SDK] Failed to dismiss Source Control banner: " + ex.Message);
            }
        }

        private void StartConnectionTest(NX10Environment env)
        {
            try
            {
                CancelActiveConnectionTest();

                string envLabel = env == NX10Environment.Production ? "Production" : "Staging";
                string apiKey = _working.ResolveApiKeyForEnvironment(env);
                if (string.IsNullOrEmpty(apiKey))
                {
                    SetTestStatus(
                        envLabel + " key is empty. Enter a " + envLabel + " API key above or set "
                        + (env == NX10Environment.Production
                            ? NX10Configuration.ProductionApiKeyEnvVar
                            : NX10Configuration.StagingApiKeyEnvVar)
                        + ".",
                        "status-err");
                    return;
                }

                SessionStartRequest requestModel = new SessionStartRequest
                {
                    ApiKey = apiKey,
                    DeviceIdentifier = "unity-editor-config-test-" + SanitizeDeviceId(SystemInfo.deviceUniqueIdentifier),
                    Platform = Platform.Editor,
                    AppVersion = !string.IsNullOrEmpty(Application.version) ? Application.version : "0.0.0",
                    BuildNumber = "editor-config-test",
                    Demo = false
                };
                requestModel.SetSdkVersion(NX10SDK.SdkVersion);

                if (!SessionJsonCodec.TrySerializeSessionStartRequest(requestModel, out string jsonBody, out string serializeError))
                {
                    SetTestStatus("Failed to build " + envLabel + " test request: " + serializeError, "status-err");
                    return;
                }

                string url = NX10Endpoints.GetSessionStartUrl(env);
                byte[] bodyBytes = System.Text.Encoding.UTF8.GetBytes(jsonBody);

                UnityWebRequest webRequest = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
                UploadHandlerRaw uploadHandler = new UploadHandlerRaw(bodyBytes);
                uploadHandler.contentType = "application/json";
                webRequest.uploadHandler = uploadHandler;
                webRequest.downloadHandler = new DownloadHandlerBuffer();
                webRequest.SetRequestHeader("content-type", "application/json");
                webRequest.timeout = ConnectionTestTimeoutSeconds;

                _activeTestRequest = webRequest;
                _activeTestEnvironment = env;
                _activeTestOperation = webRequest.SendWebRequest();

                SetTestButtonsEnabled(false);
                SetTestStatus("Testing " + envLabel + " key against " + url + "...", "status-neutral");

                if (!_isPollingConnectionTest)
                {
                    _isPollingConnectionTest = true;
                    EditorApplication.update += PollActiveConnectionTest;
                }
            }
            catch (Exception ex)
            {
                CancelActiveConnectionTest();
                SetTestStatus("Connection test failed to start: " + ex.Message, "status-err");
            }
        }

        private void PollActiveConnectionTest()
        {
            try
            {
                if (_activeTestRequest == null || _activeTestOperation == null)
                {
                    StopPolling();
                    SetTestButtonsEnabled(true);
                    return;
                }

                if (!_activeTestOperation.isDone)
                {
                    return;
                }

                UnityWebRequest finishedRequest = _activeTestRequest;
                NX10Environment env = _activeTestEnvironment;
                _activeTestRequest = null;
                _activeTestOperation = null;
                StopPolling();
                SetTestButtonsEnabled(true);

                long statusCode = 0L;
                string responseBody = string.Empty;
                string transportError = string.Empty;

                try
                {
                    if (finishedRequest.result == UnityWebRequest.Result.ConnectionError
                        || finishedRequest.result == UnityWebRequest.Result.DataProcessingError)
                    {
                        statusCode = 0L;
                        transportError = finishedRequest.error ?? "Network error";
                    }
                    else
                    {
                        statusCode = finishedRequest.responseCode;
                        responseBody = finishedRequest.downloadHandler != null
                            ? (finishedRequest.downloadHandler.text ?? string.Empty)
                            : string.Empty;
                        if (statusCode <= 0L)
                        {
                            transportError = finishedRequest.error ?? string.Empty;
                        }
                    }
                }
                finally
                {
                    try { finishedRequest.Dispose(); } catch { }
                }

                ConnectionTestSummary summary = NX10ConnectionTestFormatter.EvaluateResponse(
                    env,
                    statusCode,
                    responseBody,
                    transportError);

                string styleClass = summary.Outcome == ConnectionTestOutcome.Collecting
                    ? "status-ok"
                    : (summary.Outcome == ConnectionTestOutcome.KeyAcceptedCollectionOff ? "status-warn" : "status-err");
                SetTestStatus(summary.Message, styleClass);
            }
            catch (Exception ex)
            {
                CancelActiveConnectionTest();
                SetTestStatus("Connection test error: " + ex.Message, "status-err");
            }
        }

        private void CancelActiveConnectionTest()
        {
            StopPolling();
            if (_activeTestRequest != null)
            {
                try { _activeTestRequest.Abort(); } catch { }
                try { _activeTestRequest.Dispose(); } catch { }
                _activeTestRequest = null;
            }

            _activeTestOperation = null;
            SetTestButtonsEnabled(true);
        }

        private void StopPolling()
        {
            if (_isPollingConnectionTest)
            {
                _isPollingConnectionTest = false;
                EditorApplication.update -= PollActiveConnectionTest;
            }
        }

        private void SetTestButtonsEnabled(bool enabled)
        {
            if (_testStagingButton != null) _testStagingButton.SetEnabled(enabled);
            if (_testProductionButton != null) _testProductionButton.SetEnabled(enabled);
        }

        private void SetTestStatus(string message, string statusClass)
        {
            if (_testStatusLabel == null)
            {
                return;
            }

            _testStatusLabel.text = message ?? string.Empty;
            _testStatusLabel.RemoveFromClassList("status-neutral");
            _testStatusLabel.RemoveFromClassList("status-ok");
            _testStatusLabel.RemoveFromClassList("status-warn");
            _testStatusLabel.RemoveFromClassList("status-err");
            if (!string.IsNullOrEmpty(statusClass))
            {
                _testStatusLabel.AddToClassList(statusClass);
            }
        }

        private T LoadEditorAsset<T>(string fileName) where T : UnityEngine.Object
        {
            try
            {
                T asset = AssetDatabase.LoadAssetAtPath<T>(PackageEditorRoot + fileName);
                if (asset != null)
                {
                    return asset;
                }

                MonoScript script = MonoScript.FromScriptableObject(this);
                if (script != null)
                {
                    string scriptPath = AssetDatabase.GetAssetPath(script);
                    if (!string.IsNullOrEmpty(scriptPath))
                    {
                        string dir = Path.GetDirectoryName(scriptPath);
                        if (!string.IsNullOrEmpty(dir))
                        {
                            string candidate = dir.Replace('\\', '/') + "/" + fileName;
                            return AssetDatabase.LoadAssetAtPath<T>(candidate);
                        }
                    }
                }
            }
            catch
            {
                // Fault containment: UI still renders cleanly even without optional styling/logo assets.
            }

            return null;
        }

        private static void SetEnumProperty(SerializedObject serialized, string propertyName, int value)
        {
            SerializedProperty prop = serialized.FindProperty(propertyName);
            if (prop != null)
            {
                prop.enumValueIndex = value;
            }
        }

        private static void SetStringProperty(SerializedObject serialized, string propertyName, string value)
        {
            SerializedProperty prop = serialized.FindProperty(propertyName);
            if (prop != null)
            {
                prop.stringValue = value ?? string.Empty;
            }
        }

        private static void SetBoolProperty(SerializedObject serialized, string propertyName, bool value)
        {
            SerializedProperty prop = serialized.FindProperty(propertyName);
            if (prop != null)
            {
                prop.boolValue = value;
            }
        }

        private static string TrimOrEmpty(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        }

        private static string SanitizeDeviceId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "editor";
            }

            string trimmed = raw.Trim();
            return trimmed.Length > 32 ? trimmed.Substring(0, 32) : trimmed;
        }
    }
}
#endif
