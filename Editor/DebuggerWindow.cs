using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Dreamy.Debugger.Presentation;
using Dreamy.Debugger.Reporting;
using UnityEditor;
using UnityEngine;
using Theme = Dreamy.Debugger.Foundation.UI.DebuggerPalette;
namespace Dreamy.Debugger.Editor {
    public sealed class DebuggerWindow : EditorWindow {
        public static readonly string[] PageLabels = { "General", "Access", "Cheats", "Performance", "Reports", "Layout" };
        private static readonly Color Background=Theme.Background,Card=Theme.Surface,Accent=Theme.Accent,Muted=Theme.Muted;
        private Texture2D banner;
        private readonly string[] tabs={"Overview","Access","Options","Performance","Reports"};
        private readonly string[] pages={"General","Access & security","Cheat options","Performance HUD","Report setup"};
        public Rect CaptureRect {get;private set;}
        private int selected;private bool advanced;private Vector2 scroll;private DebuggerConfiguration config;private SerializedObject serialized;
        private string status="";private FakeOutcome testOutcome;private CancellationTokenSource lifetime;
        private string relayTestStatus;
        private MessageType relayTestMessageType;
        private bool relayTestRunning;
        private enum ReportDestination { Telegram, Discord }
        private ReportDestination reportDestination;
        private bool showLocalRelaySetup, showReportOptions, showReportTools;
        private enum RelaySetupKind { Hosted, Local, TemporaryHttps }
        private RelaySetupKind relaySetupKind;
        private bool showRelaySetup, useNewRelayCredential, pythonRequired, tunnelRequired;
        private string wizardUrl = "", wizardKey = "", wizardCredential = "", wizardChat = "";
        internal static readonly bool ShowRelayInReports = false;
        private static readonly string[] AllDeliveryModes = { "Relay", "Local Only", "Direct QA" };
        private static readonly string[] VisibleDeliveryModes = { "Local Only", "Direct QA" };
        private ReportHttpsSetup httpsSetup;
        [MenuItem("Window/Dreamy Debugger/Settings",priority=100)]
        public static void Open(){var w=GetWindow<DebuggerWindow>("Dreamy Debugger");w.minSize=new Vector2(440,500);}
        [MenuItem("Window/Dreamy Debugger/Telegram & Reports",priority=102)]
        public static void OpenReports(){Open();GetWindow<DebuggerWindow>().selected=4;}
        [MenuItem("Window/Dreamy Debugger/Cheat Panel",priority=99)]
        public static void OpenCheatPanel(){Open();GetWindow<DebuggerWindow>().selected=2;if(EditorApplication.isPlaying && DebuggerRuntime.Instance!=null)DebuggerRuntime.Instance.Open(DefaultTabs.Options);}
        [MenuItem("Tools/Dreamy Debugger/Advanced/Access settings",priority=101)]private static void Settings(){Open();GetWindow<DebuggerWindow>().selected=1;}
        private void OnEnable(){lifetime=new CancellationTokenSource();relayTestRunning=false;relayTestStatus=null;config=DebuggerProjectSettings.instance.Configuration;if(config==null){var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();if(scene.IsValid())config=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<DebuggerRuntime>(true)).Select(r=>r.ConfigurationAsset).FirstOrDefault(c=>c!=null); }EditorApplication.playModeStateChanged+=OnPlayMode;}
        private void OnDisable(){wizardCredential="";wizardKey="";EditorApplication.playModeStateChanged-=OnPlayMode;httpsSetup?.Dispose();httpsSetup=null;lifetime?.Cancel();lifetime?.Dispose();}
        private void OnPlayMode(PlayModeStateChange state){Repaint();}
        private static GUIStyle Label(int size,Color color,bool bold=false)=>new GUIStyle(EditorStyles.label){font=AssetDatabase.LoadAssetAtPath<Font>("Packages/com.dreamy.debugger/Runtime/Branding/Material/"+(bold?"Barlow-SemiBold.ttf":"Barlow-Regular.ttf")),fontSize=size,fontStyle=FontStyle.Normal,normal={textColor=color},wordWrap=true};
        private static void Rule(Rect rect,Color color)=>EditorGUI.DrawRect(rect,color);
        private void OnGUI(){
            CaptureRect=new Rect(GUIUtility.GUIToScreenPoint(Vector2.zero),position.size);
            Rule(new Rect(0,0,position.width,position.height),Background);
            Rule(new Rect(0,0,position.width,58),Theme.Surface);
            if(banner==null)banner=AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/com.dreamy.debugger/Runtime/Branding/Material/Wordmark.png");
            if(banner!=null)GUI.DrawTexture(new Rect(16,17,108,26),banner,ScaleMode.ScaleToFit,true);
            GUI.Label(new Rect(142,16,position.width-250,30),"Debugger",Label(20,Theme.Ivory,true));
            GUI.Label(new Rect(position.width-94,21,80,24),DreamyDebug.Version,Label(11,Muted));
            Rule(new Rect(0,58,position.width,1),Theme.Border);
            GUI.Label(new Rect(16,72,138,24),"Project configuration",Label(12,Muted));
            var next=(DebuggerConfiguration)EditorGUI.ObjectField(new Rect(154,72,position.width-208,24),config,typeof(DebuggerConfiguration),false);
            if(next!=config){showRelaySetup=false;wizardCredential="";wizardKey="";httpsSetup?.Dispose();httpsSetup=null;config=next;serialized=null;DebuggerProjectSettings.instance.Configuration=config;DebuggerProjectSettings.instance.SaveSettings();}
            using(new EditorGUI.DisabledScope(config==null))if(GUI.Button(new Rect(position.width-46,72,30,24),new GUIContent("◎","Locate configuration asset"))){EditorGUIUtility.PingObject(config);}
            var names=PageLabels;
            var order=new[]{0,1,2,3,4,5};
            var tabWidth=(position.width-24)/6;
            for(var index=0;index<order.Length;index++){
                var i=order[index];var rect=new Rect(12+index*tabWidth,108,tabWidth,36);
                var style=Label(position.width<540?11:13,i==selected?Theme.Ivory:Muted,i==selected);style.alignment=TextAnchor.MiddleCenter;
                if(GUI.Button(rect,names[i],style)){selected=i;scroll=Vector2.zero;GUI.FocusControl(null);}
                if(i==selected)Rule(new Rect(rect.x+6,rect.yMax-2,rect.width-12,2),Accent);
            }
            Rule(new Rect(12,145,position.width-24,1),Theme.Border);
            GUILayout.BeginArea(new Rect(16,160,position.width-32,position.height-200));
            GUILayout.Label(selected==5?"Layout":pages[selected],Label(20,Theme.Ivory,true));GUILayout.Space(4);
            GUILayout.Label(Subtitle(),Label(12,Muted));GUILayout.Space(12);
            scroll=EditorGUILayout.BeginScrollView(scroll);
            if(selected!=0){
                if(config==null){EditorGUILayout.HelpBox("Select a project-owned configuration or create one.",MessageType.Info);if(GUILayout.Button("Create project configuration"))CreateConfig();}
                else{serialized=new SerializedObject(config);serialized.Update();}
            }
            switch(selected){case 0:Overview();break;case 1:AccessPage();break;case 2:OptionsPage();break;case 3:PerformancePage();break;case 4:ReportPage();break;case 5:LayoutPage();break;}
            if(serialized!=null && config!=null && selected>0)serialized.ApplyModifiedProperties();
            if(!string.IsNullOrEmpty(status)){GUILayout.Space(12);EditorGUILayout.HelpBox(status,MessageType.Info);}
            EditorGUILayout.EndScrollView();GUILayout.EndArea();
            Rule(new Rect(0,position.height-28,position.width,28),Theme.Surface);
            GUI.Label(new Rect(16,position.height-22,position.width-130,20),config!=null?"Changes are saved to the selected asset.":"Select a configuration to edit.",Label(10,Muted));
            GUI.Label(new Rect(position.width-96,position.height-22,80,20),EditorApplication.isPlaying?"PLAY MODE":"EDITOR",Label(10,Muted));
        }
        private string Subtitle(){switch(selected){case 0:return "One workspace for your internal tools.";case 1:return "Deliberate access. Configurable gestures and credentials.";case 2:return "Typed controls, clear groups and explicit ownership.";case 3:return "A small HUD with a bounded cost.";case 4:return "Choose a delivery mode and follow its checklist.";case 5:return "Anchors, hidden entry and compact pinned overlays.";default:return "A phase is accepted only when its matching checks pass.";}}
        private void Section(string title,string description){GUILayout.Space(6);GUILayout.Label(title,Label(15,Theme.Ivory,true));GUILayout.Label(description,Label(12,Muted));GUILayout.Space(10);}
        private void Field(string name,string label=null){if(serialized!=null){var p=serialized.FindProperty(name);if(p!=null){if(label==null)EditorGUILayout.PropertyField(p,true);else EditorGUILayout.PropertyField(p,new GUIContent(label),true);GUILayout.Space(4);}}}
        private void Overview(){
            Section("DREAMY DEBUGGER","Console, options, profiler, system information and local-first bug reports.");
            GUILayout.Label("5 taps + 0000 by default",Label(18,Accent,true));GUILayout.Space(8);
            GUILayout.Label("Runtime controls use the project registry. Game-specific commands and service bindings stay in your imported sample.",Label(12,Muted));GUILayout.Space(18);
            var profile=DebuggerProjectSettings.instance;
            var loading=(DebuggerLoadingMode)EditorGUILayout.EnumPopup("Loading mode",profile.Loading);
            if(loading!=profile.Loading){profile.Loading=loading;profile.SaveSettings();}
            EditorGUILayout.HelpBox("Automatic: Play any scene, tap the top-left corner five times and enter 0000. No sample or bootstrap required. An authored scene bootstrap takes precedence.",MessageType.Info);
            if(advanced && GUILayout.Button("Import editable cheat sample"))DebuggerAssetBuilder.InstallSample();
            advanced=EditorGUILayout.Foldout(advanced,"Optional sample",true);
            RuntimePanelActions(DefaultTabs.Console);
        }
        private void AccessPage(){Section("ACCESS POLICY","Tap count and credential are project configuration; PIN preserves leading zeroes.");Field("Mode");EditorGUILayout.HelpBox("Runtime Cheats keeps the full debugger and cheats available without Development Build. The configured gesture and credential still apply. Direct QA reporting requires Development Build; use Local Only or Relay for a regular build.",MessageType.Info);Field("RequiredTaps");Field("TapGapSeconds");Field("SequenceTimeoutSeconds");Field("Credential");Field("Passphrase");Field("SessionSeconds");Field("ShowCornerTrigger","Enable hidden tap trigger");DrawTapPosition();Field("PersistRuntimePreferences");Field("PreferenceRevision");EditorGUILayout.HelpBox("Release diagnostics has no cheat UI. Local credentials prevent accidental access and do not authorize server operations.",MessageType.None);}
        private void OptionsPage(){Section("GROUPED CHEAT OPTIONS","Boolean • number • enum • text • read-only • action");GUILayout.Label("Register a typed category/container with CheatRegistry.Register(...). Dispose its registration when the owner closes. The runtime panel reads the same registry and rechecks access on every mutation.",EditorStyles.wordWrappedLabel);
            RuntimePanelActions(DefaultTabs.Options);
            if(EditorApplication.isPlaying && DebuggerRuntime.Instance!=null){foreach(var option in DebuggerRuntime.Instance.Cheats.Snapshot())EditorGUILayout.LabelField(option.Category+" / "+option.DisplayName,option.IsAction?"Action":option.ValueType.Name);}
        }
        private void RuntimePanelActions(DefaultTabs tab){
            GUILayout.Space(14);
            if(EditorApplication.isPlaying){
                var runtime=DebuggerRuntime.Instance;
                if(runtime==null){EditorGUILayout.HelpBox("No active debugger runtime. Check Loading mode, scene bootstrap state and configuration Mode.",MessageType.Warning);return;}
                EditorGUILayout.HelpBox(runtime.Access.IsUnlocked?"Debugger unlocked. Cheat controls are in the runtime Cheats tab.":"Open the runtime panel, then enter your configured PIN (default 0000).",MessageType.Info);
                if(GUILayout.Button(tab==DefaultTabs.Options?"Open cheat panel in Game view":"Open runtime console in Game view",GUILayout.Height(36))){runtime.Open(tab);EditorApplication.ExecuteMenuItem("Window/General/Game");}
                return;
            }
            if(DebuggerProjectSettings.instance.Loading==DebuggerLoadingMode.Automatic){EditorGUILayout.HelpBox("Enter Play Mode to use the debugger. A configuration asset is optional; defaults are 5 taps + 0000, HUD Off, reports local only.",MessageType.Info);return;}
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var host=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<DebuggerRuntime>(true)).FirstOrDefault();
            EditorGUILayout.HelpBox(host==null?"This scene has no debugger bootstrap. Add it to the startup scene, then enter Play Mode to open the cheat panel.":"Debugger bootstrap is present. Enter Play Mode, then click Open cheat panel here or tap the top-left corner 5 times and enter 0000 (default configuration).",host==null?MessageType.Warning:MessageType.Info);
            if(host==null && GUILayout.Button("Add debugger bootstrap to current scene",GUILayout.Height(36))){try{DebuggerAssetBuilder.AddBootstrapToActiveScene();status="Debugger added. Save the scene and enter Play Mode.";}catch(Exception e){status=e.Message;}}
        }
        private void PerformancePage(){
            if(config==null || serialized==null)return;
            Field("InitialHud");
            Field("HudTapToCycle","Tap FPS to cycle");Field("HudCloseButton","Show close button");Field("HudDragEnabled","Free drag");
            DrawHudPreview((HudMode)serialized.FindProperty("InitialHud").enumValueIndex);
            EditorGUILayout.HelpBox("HUD starts at the bottom left. Drag its grip to place it freely. Runtime keeps your display mode and position on this device.",MessageType.Info);
            if(EditorApplication.isPlaying && DebuggerRuntime.Instance!=null){var runtime=DebuggerRuntime.Instance;var current=runtime.Hud!=null?runtime.Hud.Mode:HudMode.Off;var next=(HudMode)EditorGUILayout.EnumPopup("HUD mode",current);if(next!=current)runtime.SetHud(next);}
        }
        private void LayoutPage()
        {
            Section("OVERLAY LAYOUT","HUD uses the full viewport; panel and access dialog respect the safe area.");
            DrawTapPosition();GUILayout.Space(12);
            EditorGUILayout.LabelField("HUD safe area","Off (full viewport)");EditorGUILayout.LabelField("Panel safe area","On");
            EditorGUILayout.HelpBox("Pinned categories start as compact chips. Expand only when needed. Console can be docked with its pin button.",MessageType.None);
        }
        private void DrawTapPosition(){
            if(serialized==null)return;
            GUILayout.Label("Tap trigger position",EditorStyles.boldLabel);
            var property=serialized.FindProperty("TapPosition");
            var positions=new[]{PinAlignment.TopLeft,PinAlignment.TopCenter,PinAlignment.TopRight,PinAlignment.CenterLeft,PinAlignment.CenterLeft,PinAlignment.CenterRight,PinAlignment.BottomLeft,PinAlignment.BottomCenter,PinAlignment.BottomRight};
            var labels=new[]{"Top left","Top center","Top right","Center left","","Center right","Bottom left","Bottom center","Bottom right"};
            for(var row=0;row<3;row++){EditorGUILayout.BeginHorizontal();for(var col=0;col<3;col++){var i=row*3+col;using(new EditorGUI.DisabledScope(i==4)){var selected=property.intValue==(int)positions[i] && i!=4;if(GUILayout.Toggle(selected,labels[i],"Button",GUILayout.Height(32)) && i!=4)property.intValue=(int)positions[i];}}EditorGUILayout.EndHorizontal();}
        }
        private void DrawHudPreview(HudMode mode){
            var rect=EditorGUILayout.GetControlRect(false,mode==HudMode.Detailed?150:112);
            Rule(rect,Theme.Surface);GUI.Label(new Rect(rect.x+12,rect.y+8,rect.width-24,20),"SAMPLE PREVIEW • NOT LIVE",Label(10,Muted));
            if(mode==HudMode.Off){GUI.Label(new Rect(rect.x+12,rect.y+42,rect.width-24,30),"HUD off",Label(22,Theme.Ivory));return;}
            Rule(new Rect(rect.x+12,rect.y+35,Mathf.Min(280,rect.width-24),2),Theme.Brand);
            GUI.Label(new Rect(rect.x+20,rect.y+44,rect.width-40,32),"60 fps   ·   16.7 ms",Label(22,Theme.Ivory,true));
            if(mode==HudMode.Compact || mode==HudMode.Detailed)GUI.Label(new Rect(rect.x+20,rect.y+80,rect.width-40,24),"RAM 414 MB",Label(12,Muted));
            if(mode==HudMode.Detailed)GUI.Label(new Rect(rect.x+20,rect.y+112,rect.width-40,24),"avg 59.8    1% 53    .1% 47",Label(12,Muted));
        }
        private readonly DirectQaSetupWizard directQaWizard=new DirectQaSetupWizard();

        private void ReportPage()
        {
            if (serialized == null || config == null) return;

            var mode=serialized.FindProperty("ReportingMode");
            var previousMode = mode.enumValueIndex;
            if (ShowRelayInReports)
                mode.enumValueIndex = EditorGUILayout.Popup("Delivery mode", previousMode, AllDeliveryModes);
            else
            {
                var selectedMode = previousMode == (int)ReportingMode.Relay ? -1 : previousMode - 1;
                EditorGUI.BeginChangeCheck();
                var nextMode = EditorGUILayout.Popup("Delivery mode", selectedMode, VisibleDeliveryModes);
                if (EditorGUI.EndChangeCheck() && nextMode >= 0 && nextMode < VisibleDeliveryModes.Length)
                    mode.enumValueIndex = nextMode + 1;
            }
            if (mode.enumValueIndex != previousMode)
            {
                showRelaySetup = false;
                wizardCredential = wizardKey = wizardChat = "";
            }
            var reportingMode=(ReportingMode)mode.enumValueIndex;
            GUILayout.Space(6);
            switch(reportingMode)
            {
                case ReportingMode.LocalOnly: DrawLocalReports(); break;
                case ReportingMode.DirectQa: directQaWizard.Draw(config,serialized,lifetime.Token,Repaint); break;
                case ReportingMode.Relay:
                    if (ShowRelayInReports) DrawRelayReports();
                    else EditorGUILayout.HelpBox("This configuration uses a saved relay. Select Local Only or Direct QA to change delivery mode.", MessageType.Info);
                    break;
            }
            if(EditorApplication.isPlaying)
                EditorGUILayout.LabelField("Restart Play Mode to apply delivery changes.",EditorStyles.wordWrappedMiniLabel);

            GUILayout.Space(10);
            showReportOptions = EditorGUILayout.Foldout(showReportOptions, "Advanced report options", true);
            if (!showReportOptions) return;
            foreach (var property in new[] { "AutoReportErrors", "AllowAutoReportingControls", "AllowScreenshots",
                "ReportCooldownSeconds", "ScreenshotLongEdge", "UploadDuringGameplay" })
                Field(property);

            Section("SCREENSHOT MODE","In-game Screenshot tab: local full-resolution PNG, separate from reports.");
            Field("ScreenshotRestoreKey");Field("ScreenshotRestoreTouchHoldSeconds");Field("ScreenshotCaptureKey");Field("ScreenshotOutputSubdirectory");
            EditorGUILayout.HelpBox("Mark gameplay UI roots with ScreenshotHideTarget, or choose AllCanvases in Screenshot Mode. Restore/cancel with the configured key or a three-finger hold. UI Toolkit and OnGUI need project-specific integration.",MessageType.Info);
            showReportTools=EditorGUILayout.Foldout(showReportTools,"Developer test tools",true);
            if(!showReportTools)return;
            if (ShowRelayInReports && reportingMode == ReportingMode.Relay)
            {
                Field("UploadsEnabled", "Enable in-game sending");
                showLocalRelaySetup = EditorGUILayout.Foldout(showLocalRelaySetup, "Manual relay controls", true);
                if (showLocalRelaySetup)
                {
                    using (new EditorGUI.DisabledScope(relayTestRunning))
                    {
                        TelegramRelaySettings.DrawSettings(reportDestination.ToString());
                        if (httpsSetup == null) httpsSetup = new ReportHttpsSetup(Repaint);
                        httpsSetup.Draw(serialized);
                    }
                }
            }
            if(ShowRelayInReports && reportingMode==ReportingMode.Relay && GUILayout.Button("Open relay setup folder")){var package=UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.dreamy.debugger/package.json");if(package!=null)EditorUtility.RevealInFinder(System.IO.Path.Combine(package.resolvedPath,"Tools~/relay"));}
            testOutcome=(FakeOutcome)EditorGUILayout.EnumPopup("Fake scenario",testOutcome);
            if(GUILayout.Button("Simulate delivery — no network"))Simulate();if(GUILayout.Button("Create + send [FAKE] screenshot report"))SendFake();
            if(EditorApplication.isPlaying && DebuggerRuntime.Instance!=null && GUILayout.Button("Upload queued reports now"))FlushReports();
        }

        private void DrawLocalReports()
        {
            using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                DirectQaSetupWizard.Step("1  Save reports on this device",config.Mode!=DebuggerMode.Off);
                if(config.Mode==DebuggerMode.Off)
                    EditorGUILayout.LabelField("Enable the debugger in Access to collect reports.",EditorStyles.wordWrappedMiniLabel);
                var screenshots=serialized.FindProperty("AllowScreenshots");
                DirectQaSetupWizard.Step("2  Attach a screenshot (optional)",screenshots.boolValue);
                Field("AllowScreenshots","Attach a screenshot");
                DirectQaSetupWizard.Step("3  Export when needed",false);
                EditorGUILayout.LabelField("In the game, open Report, save a report, then use Export or Share.",EditorStyles.wordWrappedMiniLabel);
            }
        }

        private void DrawRelayReports()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var uploads = serialized.FindProperty("UploadsEnabled");
                var address = serialized.FindProperty("RelayUrl").stringValue;
                EditorGUILayout.LabelField(uploads.boolValue ? "Relay sending enabled" : "Relay sending off", EditorStyles.boldLabel);
                if (Uri.TryCreate(address, UriKind.Absolute, out var current) && current.UserInfo.Length == 0 &&
                    !ReportRedactor.ContainsProviderCredential(address))
                    EditorGUILayout.LabelField(current.IsLoopback ? "Local relay ? Editor only" : current.Host, EditorStyles.wordWrappedMiniLabel);

                if (!showRelaySetup)
                {
                    if (GUILayout.Button("Set up relay", GUILayout.Height(30)))
                    {
                        wizardUrl = address;
                        wizardKey = serialized.FindProperty("LimitedClientKey").stringValue;
                        var mobile = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android ||
                            EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS;
                        relaySetupKind = current != null && !current.IsLoopback ? RelaySetupKind.Hosted :
                            mobile ? RelaySetupKind.TemporaryHttps : RelaySetupKind.Local;
                        if (current != null && current.IsLoopback &&
                            address == TelegramRelaySettings.GetLocalRelayUrl("Discord"))
                            reportDestination = ReportDestination.Discord;
                        showRelaySetup = true;
                        relayTestStatus = null;
                    }
                }
                else
                {
                    using (new EditorGUI.DisabledScope(relayTestRunning))
                    {
                        relaySetupKind = (RelaySetupKind)EditorGUILayout.Popup("Connection", (int)relaySetupKind,
                            new[] { "Existing HTTPS relay", "Local relay (Editor)", "Temporary HTTPS (mobile QA)" });
                        var nextDestination = (ReportDestination)EditorGUILayout.EnumPopup("Destination", reportDestination);
                        if (nextDestination != reportDestination)
                        {
                            reportDestination = nextDestination;
                            wizardCredential = wizardChat = "";
                            relayTestStatus = null;
                        }
                        if (relaySetupKind == RelaySetupKind.Hosted)
                        {
                            wizardUrl = EditorGUILayout.TextField("Relay URL", wizardUrl);
                            wizardKey = EditorGUILayout.PasswordField("Ingest key (if required)", wizardKey);
                        }
                        else
                        {
                            useNewRelayCredential = EditorGUILayout.Popup("Credentials", useNewRelayCredential ? 1 : 0,
                                new[] { "Use saved destination", "Connect new destination" }) == 1;
                            if (useNewRelayCredential)
                            {
                                var discord = reportDestination == ReportDestination.Discord;
                                wizardCredential = EditorGUILayout.PasswordField(discord ? "Discord webhook" : "Telegram bot token", wizardCredential);
                                if (!discord) wizardChat = EditorGUILayout.TextField("Telegram chat ID", wizardChat);
                            }
                            if (relaySetupKind == RelaySetupKind.TemporaryHttps)
                                EditorGUILayout.LabelField("Keep this window open while testing. A new tunnel gets a new URL.", EditorStyles.wordWrappedMiniLabel);
                        }

                        var needsInput = relaySetupKind != RelaySetupKind.Hosted && useNewRelayCredential &&
                            (string.IsNullOrWhiteSpace(wizardCredential) ||
                             reportDestination == ReportDestination.Telegram && string.IsNullOrWhiteSpace(wizardChat));
                        using (new EditorGUI.DisabledScope(needsInput || config.Mode == DebuggerMode.Off))
                            if (GUILayout.Button(relayTestRunning ? "Setting up relay?" : "Connect, test and enable", GUILayout.Height(30)))
                                RunRelayWizardAsync();
                        if (relaySetupKind != RelaySetupKind.Hosted && pythonRequired && GUILayout.Button("Install Python"))
                            TelegramRelaySettings.OpenPythonInstaller();
                        if (relaySetupKind == RelaySetupKind.TemporaryHttps && tunnelRequired && GUILayout.Button("Install cloudflared"))
                            ReportHttpsSetup.OpenInstaller();
                        if (config.Mode == DebuggerMode.Off)
                            EditorGUILayout.LabelField("Enable the debugger in Access to turn on sending.", EditorStyles.wordWrappedMiniLabel);
                        if (!relayTestRunning && GUILayout.Button("Close setup", EditorStyles.miniButton))
                        {
                            showRelaySetup = false;
                            wizardCredential = wizardKey = wizardChat = "";
                            relayTestStatus = null;
                        }
                    }
                }
                if (!string.IsNullOrEmpty(relayTestStatus))
                    EditorGUILayout.HelpBox(relayTestStatus, relayTestMessageType);
            }
        }

        private async void RunRelayWizardAsync()
        {
            var owner = lifetime;
            if (relayTestRunning || owner == null) return;
            var token = owner.Token;
            var selection = serialized;
            var oldUrl = selection.FindProperty("RelayUrl").stringValue;
            var oldKey = selection.FindProperty("LimitedClientKey").stringValue;
            var oldEnabled = selection.FindProperty("UploadsEnabled").boolValue;
            var destination = reportDestination.ToString();
            var kind = relaySetupKind;
            var url = NormalizeRelayAddress(wizardUrl);
            var key = wizardKey.Trim();
            var credential = useNewRelayCredential ? wizardCredential.Trim() : "";
            var chat = wizardChat.Trim();
            var bundle = CreateDeliveryTestBundle();
            pythonRequired = tunnelRequired = false;
            relayTestRunning = true;
            try
            {
                if (bundle == null) throw new InvalidOperationException("The sample report image is missing. Reimport Dreamy Debugger.");
                if (kind != RelaySetupKind.Hosted)
                {
                    SetRelayWizardStatus("Starting the local relay and checking its destination?", MessageType.Info);
                    (url, key) = await TelegramRelaySettings.SetUpLocalRelayAsync(destination, credential, chat, token);
                    token.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(serialized, selection))
                        throw new InvalidOperationException("Project configuration changed while setup was running. Open setup again.");
                    wizardCredential = "";
                    useNewRelayCredential = false;
                    if (kind == RelaySetupKind.TemporaryHttps)
                    {
                        SetRelayWizardStatus("Opening and verifying temporary HTTPS?", MessageType.Info);
                        if (httpsSetup == null) httpsSetup = new ReportHttpsSetup(Repaint);
                        url = await httpsSetup.ConnectTemporaryHttpsAsync(new Uri(url), key, token);
                    }
                }
                else if (!ReportHttpsSetup.TryMobileRelay(url, out _))
                    throw new InvalidOperationException("Enter a reachable HTTPS relay address, such as https://relay.example.com.");

                if (ReportRedactor.ContainsProviderCredential(key) || key.Any(c => c < 33 || c > 126))
                    throw new InvalidOperationException("Use the relay?s limited ingest key. Provider credentials stay with the relay.");
                if (!TryGetRelayTestEndpoint(url, destination.ToLowerInvariant(), out var endpoint))
                    throw new InvalidOperationException("The relay address is invalid.");

                SetRelayWizardStatus("Sending a sample report to " + destination + "?", MessageType.Info);
                var resolved = await ResolveConfiguredTestAsync(endpoint, key, destination, token);
                if (resolved.Endpoint != endpoint || resolved.Health?.fakeDelivery == true)
                    throw new InvalidOperationException("The configured relay does not serve this destination in live mode.");
                using var relay = new RelayTransport(endpoint.AbsoluteUri, key);
                var result = await relay.SendBundleAsync(bundle, token);
                token.ThrowIfCancellationRequested();
                if (result.Status != DeliveryStatus.Accepted)
                    throw new InvalidOperationException(result.DiagnosticSummary + ". Check the destination and relay settings, then retry.");
                if (!ReferenceEquals(serialized, selection) || !MatchesRelaySettings(selection, oldUrl, oldKey) ||
                    selection.FindProperty("UploadsEnabled").boolValue != oldEnabled || config.Mode == DebuggerMode.Off)
                    throw new InvalidOperationException("Project configuration changed during setup. Sending settings were not applied.");

                selection.FindProperty("RelayUrl").stringValue = url;
                selection.FindProperty("LimitedClientKey").stringValue = key;
                selection.FindProperty("UploadsEnabled").boolValue = true;
                selection.ApplyModifiedProperties();
                AssetDatabase.SaveAssetIfDirty(config);
                showRelaySetup = false;
                wizardKey = wizardCredential = "";
                SetRelayWizardStatus("Sending enabled. Check " + destination + " for Report ID " + bundle.Report.Id + ".", MessageType.Info);
            }
            catch (TelegramRelaySettings.PythonRequiredException)
            {
                pythonRequired = true;
                SetRelayWizardStatus("Install Python, then run setup again.", MessageType.Warning);
            }
            catch (ReportHttpsSetup.TunnelRequiredException)
            {
                tunnelRequired = true;
                SetRelayWizardStatus("Install cloudflared, then run setup again.", MessageType.Warning);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (InvalidOperationException error)
            {
                if (!token.IsCancellationRequested && ReferenceEquals(lifetime, owner))
                    SetRelayWizardStatus(error.Message, MessageType.Warning);
            }
            catch (Exception)
            {
                if (!token.IsCancellationRequested && ReferenceEquals(lifetime, owner))
                    SetRelayWizardStatus("Relay setup could not complete. Check your network and try again.", MessageType.Warning);
            }
            finally
            {
                if (ReferenceEquals(lifetime, owner) && !token.IsCancellationRequested)
                {
                    relayTestRunning = false;
                    Repaint();
                }
            }
        }

        private void SetRelayWizardStatus(string message, MessageType type)
        {
            relayTestStatus = message;
            relayTestMessageType = type;
            Repaint();
        }

        internal static string NormalizeRelayAddress(string text)
        {
            var input = text?.Trim() ?? "";
            if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) ||
                uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                return input;

            var path = uri.AbsolutePath.TrimEnd('/');
            if (path.Length == 0) return new UriBuilder(uri) { Path = "/reports" }.Uri.AbsoluteUri;
            return path.EndsWith("/reports", StringComparison.Ordinal)
                ? new UriBuilder(uri) { Path = path }.Uri.AbsoluteUri
                : input;
        }

        private static bool MatchesRelaySettings(SerializedObject selection, string url, string key)
        {
            if (selection?.targetObject == null) return false;
            selection.Update();
            return selection.FindProperty("ReportingMode").enumValueIndex == (int)ReportingMode.Relay &&
                selection.FindProperty("RelayUrl").stringValue == url &&
                selection.FindProperty("LimitedClientKey").stringValue == key;
        }

        private static bool TryGetRelayTestEndpoint(string relayUrl, string route, out Uri endpoint)
        {
            endpoint = null;
            if (ReportRedactor.ContainsProviderCredential(relayUrl) ||
                !Uri.TryCreate(relayUrl?.Trim(), UriKind.Absolute, out var relay) ||
                (relay.Scheme != Uri.UriSchemeHttps && !(relay.Scheme == Uri.UriSchemeHttp && relay.IsLoopback)) ||
                relay.UserInfo.Length != 0 || relay.Query.Length != 0 || relay.Fragment.Length != 0)
                return false;

            var path = relay.AbsolutePath.TrimEnd('/');
            if (!path.EndsWith("/reports", StringComparison.Ordinal)) return false;
            endpoint = new UriBuilder(relay) { Path = path + "/" + route + "-test" }.Uri;
            return true;
        }

        [Serializable]
        private sealed class LocalRelayHealth
        {
            public string service;
            public bool fakeDelivery;
            public bool supportsFullTest;
            public string localTelegramProfile;
            public string localDiscordProfile;

            public string Destination => service != "dreamy.debugger" || fakeDelivery ? null
                : !string.IsNullOrEmpty(localDiscordProfile) && string.IsNullOrEmpty(localTelegramProfile) ? "Discord"
                : !string.IsNullOrEmpty(localTelegramProfile) && string.IsNullOrEmpty(localDiscordProfile) ? "Telegram" : null;
        }

        private static async Task<LocalRelayHealth> GetLocalRelayHealthAsync(Uri endpoint, CancellationToken token)
        {
            if (!endpoint.IsLoopback || endpoint.Scheme != Uri.UriSchemeHttp ||
                (endpoint.AbsolutePath != "/reports/telegram-test" && endpoint.AbsolutePath != "/reports/discord-test"))
                return null;

            var address = new UriBuilder(endpoint) { Path = "/health" }.Uri;
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
            {
                Timeout = TimeSpan.FromSeconds(2),
                MaxResponseContentBufferSize = 4096
            };
            try
            {
                using var response = await http.GetAsync(address, token);
                if (!response.IsSuccessStatusCode) return null;
                var health = JsonUtility.FromJson<LocalRelayHealth>(await response.Content.ReadAsStringAsync());
                return health?.service == "dreamy.debugger" ? health : null;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
            catch (HttpRequestException) { return null; }
            catch (ArgumentException) { return null; }
        }

        private static async Task<(Uri Endpoint, string Key, LocalRelayHealth Health)> ResolveConfiguredTestAsync(Uri endpoint, string key,
            string destination, CancellationToken token)
        {
            var health = await GetLocalRelayHealthAsync(endpoint, token);
            if (health?.Destination == null) return (endpoint, key, health);
            if (health.Destination == destination) return (endpoint, key, health);

            var localUrl = TelegramRelaySettings.GetLocalRelayUrl(destination);
            if (TryGetRelayTestEndpoint(localUrl, destination.ToLowerInvariant(), out var localEndpoint))
            {
                var localHealth = await GetLocalRelayHealthAsync(localEndpoint, token);
                if (localHealth?.Destination == destination) return (localEndpoint, TelegramRelaySettings.ReadLocalIngestKey(destination), localHealth);
            }
            return (null, "", null);
        }

        private static ReportBundle CreateDeliveryTestBundle()
        {
            const string screenshotPath = "Packages/com.dreamy.debugger/Editor/RelaySampleScreenshot.bytes";
            var screenshot = AssetDatabase.LoadAssetAtPath<TextAsset>(screenshotPath)?.bytes;
            if (screenshot == null || screenshot.Length == 0) return null;

            const string context = "app=com.dreamy.debugger.sample\nversion=0.4.2\nunity=6000.0\nplatform=Android\n" +
                "device=Pixel 7\nos=Android 14\nscene=Assets/Scenes/Lobby.unity";
            const string stack = "ShopPanel.Refresh() (at Assets/Scripts/ShopPanel.cs:42)\n" +
                "ShopController.Open() (at Assets/Scripts/ShopController.cs:87)\n" +
                "LobbyMenu.OnShopPressed() (at Assets/Scripts/LobbyMenu.cs:113)";
            var now = DateTime.UtcNow;
            var details = new ReportDetails("delivery-test", "Exception", stack, 3, now.AddSeconds(-4), now,
                58.7, 356 * 1024L * 1024L, 512 * 1024L * 1024L, now);
            var report = new DiagnosticReport("NullReferenceException: Shop could not load after reconnecting", "QA 128", isSynthetic: true);
            return new ReportBundle(report, context, screenshot, "synthetic 1440 × 810 screenshot", now, details);
        }
        private enum FakeOutcome {Success,Offline,RateLimited,ServerError,Rejected,Timeout,Canceled}
        private sealed class SimulationTransport : IReportTransport {
            public FakeOutcome Outcome;
            public async Task<DeliveryStatus> SendAsync(DiagnosticReport report,CancellationToken token){
                await Task.Delay(100,token);
                if(Outcome==FakeOutcome.Timeout)throw new TimeoutException("Synthetic timeout");
                return Outcome==FakeOutcome.Success?DeliveryStatus.Accepted:Outcome==FakeOutcome.Rejected?DeliveryStatus.Rejected:DeliveryStatus.Retry;
            }
        }
        private async void Simulate(){
            using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)){
                var owner=lifetime;var fake=new SimulationTransport{Outcome=testOutcome};
                var task=new ReportDispatcher(fake).SendAsync(new DiagnosticReport("[FAKE] Editor scenario","editor",true),cancel.Token);
                if(testOutcome==FakeOutcome.Canceled)cancel.Cancel();
                var result=await task;if(this!=null && ReferenceEquals(owner,lifetime)){status="[FAKE] "+result+" — no network request";Repaint();}
            }
        }
        private async void FlushReports(){var token=lifetime.Token;await DebuggerRuntime.Instance.FlushPendingAsync();if(this!=null&&!token.IsCancellationRequested){status="Upload tick completed; relay acceptance differs from destination delivery.";Repaint();}}
        private async void SendFake(){if(!EditorApplication.isPlaying || DebuggerRuntime.Instance==null){status="Enter Play Mode with an active debugger first.";return;}var token=lifetime.Token;var runtime=DebuggerRuntime.Instance;var ok=await runtime.CreateAndSendFakeReportAsync();if(this!=null && !token.IsCancellationRequested){status=ok?runtime.Status:"Report not saved.";Repaint();}}
        private void CreateConfig(){var path=EditorUtility.SaveFilePanelInProject("Create debugger configuration","DebuggerConfiguration","asset","Project-owned debugger configuration");if(string.IsNullOrEmpty(path))return;config=CreateInstance<DebuggerConfiguration>();AssetDatabase.CreateAsset(config,path);DebuggerProjectSettings.instance.Configuration=config;DebuggerProjectSettings.instance.SaveSettings();Selection.activeObject=config;}
    }
}
