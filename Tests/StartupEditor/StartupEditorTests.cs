using System;
using System.Collections;
using System.IO;
using Dreamy.Debugger.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace Dreamy.Debugger.Tests
{
    public sealed class StartupEditorTests
    {
        [TestCase(DebuggerMode.Off, false, false)]
        [TestCase(DebuggerMode.Off, true, false)]
        [TestCase(DebuggerMode.Development, false, false)]
        [TestCase(DebuggerMode.Development, true, true)]
        [TestCase(DebuggerMode.Qa, false, false)]
        [TestCase(DebuggerMode.Qa, true, true)]
        [TestCase(DebuggerMode.ReleaseDiagnostics, false, true)]
        [TestCase(DebuggerMode.ReleaseDiagnostics, true, true)]
        [TestCase(DebuggerMode.RuntimeCheats, false, true)]
        [TestCase(DebuggerMode.RuntimeCheats, true, true)]
        [TestCase((DebuggerMode)99, false, false)]
        [TestCase((DebuggerMode)99, true, false)]
        public void RuntimeAvailabilityHonorsBuildAndMode(DebuggerMode mode, bool development, bool expected)
        {
            Assert.That(DebuggerConfiguration.IsRuntimeEnabled(mode, development), Is.EqualTo(expected));
        }

        [Test] public void ModeValuesPreserveSerializedConfigurations()
        {
            Assert.That((int)DebuggerMode.Off, Is.EqualTo(0));
            Assert.That((int)DebuggerMode.Development, Is.EqualTo(1));
            Assert.That((int)DebuggerMode.Qa, Is.EqualTo(2));
            Assert.That((int)DebuggerMode.ReleaseDiagnostics, Is.EqualTo(3));
            Assert.That((int)DebuggerMode.RuntimeCheats, Is.EqualTo(4));
        }

        [TestCase("https://discord.com/api/webhooks/1234/fixture-token", "relay-key")]
        [TestCase("https://relay.example.test/reports", "123456789:fixture_token_with_enough_characters")]
        public void BuildRejectsProviderCredentialsInClientConfiguration(string url, string key)
        {
            var config=ScriptableObject.CreateInstance<DebuggerConfiguration>();
            try
            {
                config.RelayUrl=url;config.LimitedClientKey=key;
                var error=Assert.Throws<UnityEditor.Build.BuildFailedException>(()=>DebuggerBuildVerification.ValidateReportConfiguration(config));
                Assert.That(error.Message,Does.Not.Contain(url).And.Not.Contain(key));
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }
        [Test]public void BuildPayloadIsTemporaryAndReleaseHasNoUi()
        {
            var settings=DebuggerProjectSettings.instance;var previous=settings.Configuration;
            var config=ScriptableObject.CreateInstance<DebuggerConfiguration>();settings.Configuration=config;
            try{
                DebuggerStartupBuild.Prepare(true);
                var payload=AssetDatabase.LoadAssetAtPath<DebuggerStartupAssets>(DebuggerStartupBuild.Stage+"/Resources/DreamyDebugger/Startup.asset");
                Assert.That(payload,Is.Not.Null);Assert.That(payload.Catalog,Is.Not.Null);Assert.That(payload.Configuration,Is.Not.SameAs(config));
                DebuggerStartupBuild.Cleanup();Assert.That(Directory.Exists(DebuggerStartupBuild.Stage),Is.False);
                DebuggerStartupBuild.Prepare(false);Assert.That(Directory.Exists(DebuggerStartupBuild.Stage),Is.False);
                config.Mode=DebuggerMode.ReleaseDiagnostics;DebuggerStartupBuild.Prepare(false);
                payload=AssetDatabase.LoadAssetAtPath<DebuggerStartupAssets>(DebuggerStartupBuild.Stage+"/Resources/DreamyDebugger/Startup.asset");Assert.That(payload.Catalog,Is.Null);
                DebuggerStartupBuild.Cleanup();
                DebuggerStartupBuild.Prepare(true);DebuggerStartupBuild.Prepare(false);DebuggerStartupBuild.Cleanup(); // recover a previous interrupted stage
            }finally{DebuggerStartupBuild.Cleanup();settings.Configuration=previous;UnityEngine.Object.DestroyImmediate(config);}
        }
        [TestCase(false)]
        [TestCase(true)]
        public void RuntimeCheatsBuildIncludesFullCatalogWithoutChangingBuildType(bool development)
        {
            var settings=DebuggerProjectSettings.instance;var previous=settings.Configuration;
            var config=ScriptableObject.CreateInstance<DebuggerConfiguration>();
            config.Mode=DebuggerMode.RuntimeCheats;config.ReportingMode=ReportingMode.LocalOnly;
            settings.Configuration=config;
            try
            {
                DebuggerStartupBuild.Prepare(development);
                var payload=AssetDatabase.LoadAssetAtPath<DebuggerStartupAssets>(DebuggerStartupBuild.Stage+"/Resources/DreamyDebugger/Startup.asset");
                Assert.That(payload,Is.Not.Null);
                Assert.That(payload.Catalog,Is.Not.Null);
                Assert.That(payload.Configuration.Mode,Is.EqualTo(DebuggerMode.RuntimeCheats));
                Assert.That(payload.Configuration,Is.Not.SameAs(config));
                Assert.That(config.Mode,Is.EqualTo(DebuggerMode.RuntimeCheats));
            }
            finally{DebuggerStartupBuild.Cleanup();settings.Configuration=previous;UnityEngine.Object.DestroyImmediate(config);}
            Assert.That(Directory.Exists(DebuggerStartupBuild.Stage),Is.False);
        }

        [Test]public void StagingNeverDeletesAnUnownedDirectory()
        {
            Directory.CreateDirectory(DebuggerStartupBuild.Stage);File.WriteAllText(DebuggerStartupBuild.Stage+"/user.txt","keep");
            try{Assert.Throws<UnityEditor.Build.BuildFailedException>(()=>DebuggerStartupBuild.Prepare(true));Assert.That(File.ReadAllText(DebuggerStartupBuild.Stage+"/user.txt"),Is.EqualTo("keep"));}
            finally{AssetDatabase.DeleteAsset(DebuggerStartupBuild.Stage);if(Directory.Exists(DebuggerStartupBuild.Stage))Directory.Delete(DebuggerStartupBuild.Stage,true);}
        }
        [UnityTest]public IEnumerator AutomaticStartupAcrossPlayCyclesWithoutDomainOrSceneReload()
        {
            var previous=EditorSettings.enterPlayModeOptions;var enabled=EditorSettings.enterPlayModeOptionsEnabled;
            var profile=DebuggerProjectSettings.instance;var loading=profile.Loading;var config=profile.Configuration;
            profile.Loading=DebuggerLoadingMode.Automatic;profile.Configuration=null;
            EditorSettings.enterPlayModeOptionsEnabled=true;EditorSettings.enterPlayModeOptions=EnterPlayModeOptions.DisableDomainReload|EnterPlayModeOptions.DisableSceneReload;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            for(var i=0;i<2;i++){
                yield return new EnterPlayMode();
                Assert.That(DebuggerRuntime.Instance,Is.Not.Null);Assert.That(DebuggerRuntime.Instance.Catalog,Is.Not.Null);
                yield return new ExitPlayMode();
            }
            EditorSettings.enterPlayModeOptions=previous;EditorSettings.enterPlayModeOptionsEnabled=enabled;profile.Loading=loading;profile.Configuration=config;
        }
    }
}
