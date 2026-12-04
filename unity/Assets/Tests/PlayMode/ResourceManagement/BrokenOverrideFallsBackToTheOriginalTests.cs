namespace BakAgain.Tests.PlayMode.ResourceManagement {
    using BakAgain.Core;
    using BakAgain.ResourceManagement;
    using BakAgain.Tests.TestSupport;
    using Cysharp.Threading.Tasks;
    using NUnit.Framework;
    using System.Collections;
    using UnityEngine;
    using UnityEngine.AddressableAssets;
    using UnityEngine.ResourceManagement.AsyncOperations;
    using UnityEngine.TestTools;

    /// <summary>
    /// TASK-1208: the override locator claims a key before the archive's, so an override file that
    /// fails to load (here a truncated PNG) used to fail the load outright and blank the image. It now
    /// serves the game's own asset. Real Addressables and both real locators; needs the game data.
    /// </summary>
    [BakAgain.Tests.TestSupport.CheckExpectedLog]
    public class BrokenOverrideFallsBackToTheOriginalTests {
        [SetUp]
        public void RequireShippedGameData() {
            ShippedGameData.RequireOrIgnore();
        }

        [UnityTest]
        public IEnumerator ATruncatedOverridePngServesTheArchivesSprite() => UniTask.ToCoroutine(async () => {
            using (var overrides = new TempOverrideDirectory())
            using (new IsolatedResourceLocators()) {
                overrides.Write("BMX/INVMISC", "0.png", "\u0089PNG truncated");
                ResourceManagementInitializer.InitializeResourceManagement();
                ExpectedLog.Expect(LogType.Warning, "could not be loaded");

                AsyncOperationHandle<Sprite> handle = Addressables.LoadAssetAsync<Sprite>("INVMISC.BMX#0");
                await handle.ToUniTask();
                try {
                    Assert.AreEqual(AsyncOperationStatus.Succeeded, handle.Status, "the load succeeds");
                    Assert.IsNotNull(handle.Result, "with the original image in place of the broken one");
                } finally {
                    handle.Release();
                }
            }
        });
    }
}
