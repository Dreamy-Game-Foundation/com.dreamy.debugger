#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using Dreamy.Debugger.Preferences;
using Dreamy.Debugger.Presentation;
using Dreamy.Debugger.Presentation.Services;
using Dreamy.Debugger.Foundation.Service;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

namespace Dreamy.Debugger.Tests
{
    public sealed class StartupPreferencesTests
    {
        private sealed class MemoryStore : IPreferenceStorage
        {
            public string Json; public int Writes;
            public TaskCompletionSource<string[]> Pending;
            public Task<string[]> ReadAsync()=>Pending!=null?Pending.Task:Task.FromResult(new[]{Json});
            public Task WriteAsync(string json){Json=json;Writes++;return Task.CompletedTask;}
        }
        private DebuggerConfiguration config;
        private GameObject root;
        private Func<DebuggerStartupAssets> provider;
        private DebuggerStartupAssets assets;private DebuggerConfiguration defaults;
        private IEnumerator Create(MemoryStore store,PinAlignment tapPosition=PinAlignment.TopLeft)
        {
            root=new GameObject("Preferences test");root.SetActive(false);
            config=ScriptableObject.CreateInstance<DebuggerConfiguration>();config.TapPosition=tapPosition;
            var runtime=root.AddComponent<DebuggerRuntime>();runtime.ConfigurationAsset=config;runtime.PreferenceStorage=store;
            runtime.Catalog=AssetDatabase.LoadAssetAtPath<DebuggerAssetCatalog>("Packages/com.dreamy.debugger/Runtime/Prefabs/DebuggerAssets.asset");root.SetActive(true);yield return null;
        }
        [UnitySetUp]public IEnumerator SetUp(){provider=DebuggerBootstrap.AssetProvider;assets=ScriptableObject.CreateInstance<DebuggerStartupAssets>();defaults=ScriptableObject.CreateInstance<DebuggerConfiguration>();defaults.PersistRuntimePreferences=false;assets.Configuration=defaults;assets.Catalog=AssetDatabase.LoadAssetAtPath<DebuggerAssetCatalog>("Packages/com.dreamy.debugger/Runtime/Prefabs/DebuggerAssets.asset");DebuggerBootstrap.AssetProvider=()=>assets;if(DebuggerRuntime.Instance!=null)Object.Destroy(DebuggerRuntime.Instance.gameObject);yield return null;yield return null;}
        [UnityTearDown]public IEnumerator TearDown(){DebuggerBootstrap.AssetProvider=provider;Object.Destroy(assets);Object.Destroy(defaults);if(root!=null)Object.Destroy(root);if(DebuggerRuntime.Instance!=null)Object.Destroy(DebuggerRuntime.Instance.gameObject);if(config!=null)Object.Destroy(config);yield return null;yield return null;}
        [UnityTest]public IEnumerator RuntimeCheatsKeepsFullUiAndCheatsBehindAccessSession()
        {
            defaults.Mode=DebuggerMode.RuntimeCheats;defaults.AllowSceneEditing=true;
            var runtime=DebuggerBootstrap.Initialize();
            Assert.That(runtime,Is.Not.Null);Assert.That(runtime.Screenshots,Is.Not.Null);
            Assert.That(DebuggerBootstrap.Initialize(),Is.SameAs(runtime));
            var executions=0;
            using(var lease=runtime.Cheats.Register(new[]{Dreamy.Debugger.Options.CheatOption.Button("runtime-mode.test","Test","Execute",()=>executions++)}))
            {
                Assert.That(runtime.CanCheat,Is.False);Assert.That(runtime.CanInspectScene,Is.False);
                Assert.Throws<UnauthorizedAccessException>(()=>runtime.Cheats.Execute("runtime-mode.test"));
                runtime.Open(DefaultTabs.Options);yield return null;
                Assert.That(runtime.Access.IsPromptOpen,Is.True);
                runtime.Access.SubmitPin("0000");
                Assert.That(runtime.CanCheat,Is.True);Assert.That(runtime.CanInspectScene,Is.True);Assert.That(runtime.CanEditScene,Is.True);
                runtime.Cheats.Execute("runtime-mode.test");Assert.That(executions,Is.EqualTo(1));
                runtime.SetHud(HudMode.Compact);Assert.That(runtime.Hud,Is.Not.Null);
                runtime.Relock();Assert.That(runtime.CanCheat,Is.False);Assert.That(runtime.CanInspectScene,Is.False);
                Assert.Throws<UnauthorizedAccessException>(()=>runtime.Cheats.Execute("runtime-mode.test"));
                Assert.That(executions,Is.EqualTo(1));
            }
        }

        [UnityTest]public IEnumerator DefaultsNeedNoSceneHostAndManualInitializeIsIdempotent()
        {
            var runtime=DebuggerBootstrap.Initialize();Assert.That(runtime,Is.Not.Null);Assert.That(runtime.Catalog,Is.Not.Null);
            Assert.That(DebuggerBootstrap.Initialize(),Is.SameAs(runtime));Assert.That(runtime.ConfigurationAsset.RequiredTaps,Is.EqualTo(3));
            Assert.That(runtime.Hud==null || runtime.Hud.Mode==HudMode.Off,Is.True);
            runtime.Open(DefaultTabs.Options);yield return null;Assert.That(runtime.Access.IsPromptOpen,Is.True);
        }
        [UnityTest]public IEnumerator AuthoredInactiveAndOffHostsPreventFallback()
        {
            root=new GameObject("Inactive authored host");root.SetActive(false);root.AddComponent<DebuggerRuntime>();
            Assert.That(DebuggerBootstrap.Initialize(),Is.Null);root.SetActive(true);yield return null;
            Object.Destroy(root);yield return null;config=ScriptableObject.CreateInstance<DebuggerConfiguration>();config.Mode=DebuggerMode.Off;
            root=new GameObject("Off authored host");root.SetActive(false);root.AddComponent<DebuggerRuntime>().ConfigurationAsset=config;root.SetActive(true);
            Assert.That(DebuggerBootstrap.Initialize(),Is.Null);Assert.That(root,Is.Not.Null);
        }
        [UnityTest]public IEnumerator LateAuthoredHostTakesOverAutomaticOwnerWithoutDestroyingUserRoot()
        {
            var method=typeof(DebuggerBootstrap).GetMethod("AutomaticStart",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);method.Invoke(null,null);
            var old=DebuggerRuntime.Instance;Assert.That(old,Is.Not.Null);old.SetHud(HudMode.Compact);
            yield return Create(new MemoryStore());var runtime=DebuggerRuntime.Instance;
            Assert.That(runtime,Is.Not.SameAs(old));Assert.That(runtime.gameObject,Is.SameAs(root));Assert.That(runtime.Hud.Mode,Is.EqualTo(HudMode.Compact));
            yield return null;Assert.That(Object.FindObjectsByType<PerformanceHud>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length,Is.EqualTo(1));
            runtime.Open(DefaultTabs.Options);yield return null;Assert.That(runtime.Access.IsPromptOpen,Is.True);
            var duplicate=new GameObject("User duplicate");duplicate.AddComponent<DebuggerRuntime>();Assert.That(duplicate,Is.Not.Null);Assert.That(duplicate.GetComponent<DebuggerRuntime>().enabled,Is.False);Object.Destroy(duplicate);
        }
        [UnityTest]public IEnumerator UserChoiceWinsDelayedLoadAndResetCannotResurrectPins()
        {
            var store=new MemoryStore{Pending=new TaskCompletionSource<string[]>()};yield return Create(store);var runtime=DebuggerRuntime.Instance;
            Assert.That(runtime.Hud,Is.Null);runtime.SetHud(HudMode.Compact);Assert.That(runtime.Hud.Mode,Is.EqualTo(HudMode.Compact));
            runtime.ResetLocalPreferences();store.Pending.SetResult(new[]{"{\"schema\":1,\"entries\":[{\"key\":\"hud.mode\",\"value\":\"Detailed\"},{\"key\":\"pin.game.coins\",\"value\":\"1\"}]}"});yield return null;
            Assert.That(runtime.Hud.Mode,Is.EqualTo(HudMode.Off));Assert.That(runtime.Preferences.Has("pin.game.coins"),Is.False);
            runtime.SetHud(HudMode.FpsOnly);yield return null;Assert.That(runtime.Hud.Mode,Is.EqualTo(HudMode.FpsOnly));
        }
        [UnityTest]public IEnumerator HudConsoleAndCategorySurviveRestartButCheatsAndSecurityDoNot()
        {
            var store=new MemoryStore();yield return Create(store);var runtime=DebuggerRuntime.Instance;
            runtime.SetHud(HudMode.Detailed);runtime.SetHudPosition(HudPosition.BottomLeft);runtime.SetHudScale(1.25f);
            ServiceManager.GetService<IConsoleFilterState>().SetConsoleFilterState(LogType.Warning,false);
            PreferenceBridge.Set("category.Economy","1");runtime.Preferences.Set("Credential","1234");runtime.Preferences.Set("coins","9000");
            var flush=runtime.FlushPreferencesAsync();while(!flush.IsCompleted)yield return null;
            Assert.That(store.Json,Does.Not.Contain("Credential").And.Not.Contain("coins"));
            Object.Destroy(root);Object.Destroy(config);yield return null;yield return null;
            yield return Create(store);runtime=DebuggerRuntime.Instance;
            Assert.That(runtime.Hud.Mode,Is.EqualTo(HudMode.Detailed));Assert.That(runtime.Hud.Position,Is.EqualTo(HudPosition.BottomLeft));
            Assert.That(ServiceManager.GetService<IConsoleFilterState>().GetConsoleFilterState(LogType.Warning),Is.False);
            Assert.That(PreferenceBridge.Get("category.Economy","0"),Is.EqualTo("1"));Assert.That(runtime.Access.IsUnlocked,Is.False);
            runtime.SetHud(HudMode.Off);flush=runtime.FlushPreferencesAsync();while(!flush.IsCompleted)yield return null;
            Assert.That(store.Json,Does.Contain("Off"));
        }
        [UnityTest]public IEnumerator CorruptPrimaryUsesBackupAndUnknownSchemaIsIgnored()
        {
            var store=new MemoryStore{Pending=new TaskCompletionSource<string[]>()};var preferences=new RuntimePreferences(store);
            store.Pending.SetResult(new[]{"broken", "{\"schema\":1,\"entries\":[{\"key\":\"hud.mode\",\"value\":\"Compact\"}]}"});
            while(!preferences.Ready.IsCompleted)yield return null;Assert.That(preferences.GetEnum("hud.mode",HudMode.Off),Is.EqualTo(HudMode.Compact));preferences.Dispose();
            using(var next=new RuntimePreferences(new MemoryStore{Json="{\"schema\":500,\"entries\":[{\"key\":\"hud.mode\",\"value\":\"Compact\"}]}"}))Assert.That(next.GetEnum("hud.mode",HudMode.Off),Is.EqualTo(HudMode.Off));
        }
        [UnityTest]public IEnumerator ManualLoadingWaitsForExplicitInitialization()
        {
            assets.Loading=DebuggerLoadingMode.Manual;
            typeof(DebuggerBootstrap).GetMethod("AutomaticStart",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).Invoke(null,null);
            Assert.That(DebuggerRuntime.Instance,Is.Null);Assert.That(DebuggerBootstrap.Initialize(),Is.Not.Null);yield return null;
        }
        [UnityTest]public IEnumerator PendingPinsRestoreOnlyAfterUnlockAndLateRegistrationWithoutActionReplay()
        {
            var store=new MemoryStore{Json="{\"schema\":1,\"entries\":[{\"key\":\"pin.game.action\",\"value\":\"1\"}]}"};yield return Create(store);
            var runtime=DebuggerRuntime.Instance;int actions=0;
            var pins=ServiceManager.GetService<IPinnedUIService>();
            runtime.Access.RequestPrompt();runtime.Access.SubmitPin("0000");yield return null;
            using(var lease=runtime.Cheats.Register(new[]{Dreamy.Debugger.Options.CheatOption.Button("game.action","Game","Fake action",()=>actions++)})){
                yield return null;yield return null;
                var definition=ServiceManager.GetService<IOptionsService>().Options.Single(o=>o.StableId=="game.action");
                Assert.That(pins.HasPinned(definition),Is.True);Assert.That(actions,Is.Zero);
                pins.Unpin(definition);Assert.That(runtime.Preferences.Get("pin.game.action",""),Is.EqualTo("0"));
            }
        }
        [UnityTest]public IEnumerator CaptureHidingDoesNotPersistOffAndFreePositionSurvivesResize()
        {
            var store=new MemoryStore();yield return Create(store);var runtime=DebuggerRuntime.Instance;runtime.SetHud(HudMode.Detailed);
            runtime.SetHudPosition(HudPosition.Free);runtime.Preferences.Set("hud.x",.8f);runtime.Preferences.Set("hud.y",.7f);
            var hud=runtime.Hud;Assert.That(hud.NormalizedPosition.x,Is.EqualTo(.8f).Within(.001f));
            var capture=typeof(DebuggerRuntime).GetMethod("CaptureHiddenAsync",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
            var pending=(Task<CaptureResult>)capture.Invoke(runtime,new object[]{System.Threading.CancellationToken.None});while(!pending.IsCompleted)yield return null;
            Assert.That(pending.IsFaulted,Is.False);Assert.That(hud.Mode,Is.EqualTo(HudMode.Detailed));
            var flush=runtime.FlushPreferencesAsync();while(!flush.IsCompleted)yield return null;Assert.That(store.Json,Does.Contain("Detailed").And.Not.Contain("Off"));
            var rect=(RectTransform)hud.GetComponentInChildren<UnityEngine.UI.Text>().transform.parent;
            var parent=(RectTransform)rect.parent;var old=parent.sizeDelta;parent.sizeDelta=new Vector2(240,400);yield return null;
            Assert.That(hud.NormalizedPosition.x,Is.EqualTo(.8f).Within(.001f));parent.sizeDelta=old;
        }
        [UnityTest]public IEnumerator DrawerStartsClosedAndHudDefaultsBottomLeft()
        {
            yield return Create(new MemoryStore());var runtime=DebuggerRuntime.Instance;
            runtime.Access.RequestPrompt();runtime.Access.SubmitPin("0000");runtime.Open(DefaultTabs.Options);yield return null;
            Assert.That(Object.FindFirstObjectByType<Dreamy.Debugger.Presentation.UI.MobileMenuController>().IsOpen,Is.False);
            runtime.SetHud(HudMode.Compact);Assert.That(runtime.Hud.Position,Is.EqualTo(HudPosition.BottomLeft));
            Assert.That(runtime.Cheats.Snapshot().Any(o=>o.Id=="debugger.hud-scale"),Is.False);
        }
        [UnityTest]public IEnumerator HudControlsLiveInPerformanceRatherThanCheats()
        {
            yield return Create(new MemoryStore());var runtime=DebuggerRuntime.Instance;runtime.Access.RequestPrompt();runtime.Access.SubmitPin("0000");runtime.Open(DefaultTabs.Profiler);yield return null;yield return null;
            Assert.That(runtime.Cheats.Snapshot().Any(o=>o.Id.StartsWith("debugger.hud")),Is.False);
            var tab=Object.FindFirstObjectByType<Dreamy.Debugger.Presentation.UI.Tabs.ProfilerTabController>();
            Assert.That(tab.transform.Find("Viewport/Content/Dreamy HUD controls"),Is.Not.Null);
            var button=tab.GetComponentsInChildren<UnityEngine.UI.Button>().Single(b=>b.name=="HUD Compact");button.onClick.Invoke();Assert.That(runtime.Hud.Mode,Is.EqualTo(HudMode.Compact));
            tab.GetComponentsInChildren<UnityEngine.UI.Button>().Single(b=>b.name=="HUD Off").onClick.Invoke();Assert.That(runtime.Hud.Mode,Is.EqualTo(HudMode.Off));
        }
        [UnityTest]public IEnumerator TapPositionReachesRuntimeTriggerAtEveryScreenEdge()
        {
            foreach(PinAlignment position in Enum.GetValues(typeof(PinAlignment))){
                yield return Create(new MemoryStore(),position);
                Assert.That(ServiceManager.GetService<IDebugTriggerService>().Position,Is.EqualTo(position));
                Canvas.ForceUpdateCanvases();
                var trigger=Object.FindFirstObjectByType<Dreamy.Debugger.Presentation.UI.Controls.MultiTapButton>();
                Assert.That(trigger,Is.Not.Null);
                var corners=new Vector3[4];((RectTransform)trigger.transform).GetWorldCorners(corners);
                var safe=Screen.safeArea;
                foreach(var corner in corners){
                    var point=RectTransformUtility.WorldToScreenPoint(null,corner);
                    Assert.That(point.x,Is.InRange(safe.xMin-2,safe.xMax+2),position.ToString());
                    Assert.That(point.y,Is.InRange(safe.yMin-2,safe.yMax+2),position.ToString());
                }
                Object.Destroy(root);Object.Destroy(config);yield return null;yield return null;
            }
        }
        [UnityTest]public IEnumerator PointerEntryAndPinStayClickableAboveGameLoadingAndTutorialUi()
        {
            yield return Create(new MemoryStore());
            var runtime=DebuggerRuntime.Instance;
            // Other independently installed debugger packages can auto-start in this consumer.
            // Isolate their trigger raycasters while keeping the real game blocker active.
            var competing=Object.FindObjectsByType<UnityEngine.UI.GraphicRaycaster>(FindObjectsSortMode.None)
                .Where(r=>r.enabled && r.GetComponentsInChildren<MonoBehaviour>(true).Any(c=>c!=null && c.GetType().Name=="MultiTapButton" && c.GetType()!=typeof(Dreamy.Debugger.Presentation.UI.Controls.MultiTapButton))).ToArray();
            foreach(var raycaster in competing)raycaster.enabled=false;
            try {

            var blocker=new GameObject("Game loading blocker",typeof(RectTransform),typeof(Canvas),typeof(UnityEngine.UI.GraphicRaycaster));
            blocker.transform.SetParent(root.transform,false);
            var canvas=blocker.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=30000;
            var background=new GameObject("Loading background",typeof(RectTransform),typeof(UnityEngine.UI.Image));
            background.transform.SetParent(blocker.transform,false);
            var rect=(RectTransform)background.transform;rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
            yield return null;
            Action<GameObject> click=target=>{
                Canvas.ForceUpdateCanvases();
                var corners=new Vector3[4];((RectTransform)target.transform).GetWorldCorners(corners);
                var data=new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current){position=RectTransformUtility.WorldToScreenPoint(null,(corners[0]+corners[2])*.5f),button=UnityEngine.EventSystems.PointerEventData.InputButton.Left};
                var hits=new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
                UnityEngine.EventSystems.EventSystem.current.RaycastAll(data,hits);
                Assert.That(hits.Count,Is.GreaterThan(0));
                Assert.That(UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IPointerClickHandler>(hits[0].gameObject),Is.EqualTo(target),"Game UI must not intercept debugger input");
                UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,data,UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
            };
            var trigger=Object.FindFirstObjectByType<Dreamy.Debugger.Presentation.UI.Controls.MultiTapButton>();
            for(var i=0;i<3;i++){click(trigger.gameObject);Assert.That(runtime.Access.IsPromptOpen,Is.EqualTo(i==2));yield return null;}
            yield return null;
            var pin=Object.FindFirstObjectByType<Dreamy.Debugger.Presentation.UI.Controls.PinEntryControl>();
            Assert.That(pin,Is.Not.Null);
            for(var i=0;i<4;i++){click(pin.NumberButtons[0].gameObject);yield return null;}
            Assert.That(runtime.Access.IsUnlocked,Is.True);
            Assert.That(DreamyDebug.Instance.IsDebugPanelVisible,Is.True);
            Assert.That(runtime.CanCheat,Is.True);
            var prompt=AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.dreamy.debugger/Runtime/Prefabs/ConfirmationPrompt.prefab");
            Assert.That(prompt.GetComponentInChildren<Canvas>(true).sortingOrder,Is.GreaterThan(32763));
            } finally { foreach(var raycaster in competing)if(raycaster!=null)raycaster.enabled=true; }
        }

        [UnityTest]public IEnumerator DisabledOwnerCanRestartWithoutDuplicateServices()
        {
            yield return Create(new MemoryStore());var runtime=DebuggerRuntime.Instance;runtime.SetHud(HudMode.Compact);runtime.enabled=false;runtime.enabled=true;
            yield return null;yield return null;Assert.That(DebuggerRuntime.Instance,Is.SameAs(runtime));
            Assert.That(Object.FindObjectsByType<Dreamy.Debugger.Presentation.Profiler.DreamyProfilerService>(FindObjectsSortMode.None).Length,Is.LessThanOrEqualTo(1));
            runtime.Open();yield return null;Assert.That(runtime.Access.IsPromptOpen,Is.True);
        }
    }
}
#endif
