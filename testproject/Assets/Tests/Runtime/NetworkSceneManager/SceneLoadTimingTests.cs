using System.Collections;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.TestHelpers.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TestProject.RuntimeTests
{
    [TestFixture(HostOrServer.DAHost)]
    [TestFixture(HostOrServer.Host)]
    public class SceneLoadTimingTests : NetcodeIntegrationTest
    {
        protected override int NumberOfClients => 0;
        private const string k_SceneToLoad = "InSceneNetworkObject";

        public SceneLoadTimingTests(HostOrServer hostOrServer) : base(hostOrServer) { }

        private AsyncOperation m_HeldServerLoad;
        private void StopLoadingSceneEvent(SceneEvent sceneEvent)
        {
            if (sceneEvent.SceneEventType != SceneEventType.Load || sceneEvent.SceneName != k_SceneToLoad)
            {
                return;
            }
            m_HeldServerLoad = sceneEvent.AsyncOperation;
            m_HeldServerLoad.allowSceneActivation = false;
        }

        private bool m_ClientStartedSynchronize;
        private void SynchronizeStartedEvent(SceneEvent sceneEvent)
        {
            if (sceneEvent.SceneEventType == SceneEventType.Synchronize)
            {
                m_ClientStartedSynchronize = true;
            }
        }

        protected override IEnumerator OnTearDown()
        {
            GetAuthorityNetworkManager().SceneManager.OnSceneEvent -= StopLoadingSceneEvent;
            GetAuthorityNetworkManager().SceneManager.OnSceneEvent -= SynchronizeStartedEvent;
            if (m_HeldServerLoad != null)
            {
                m_HeldServerLoad.allowSceneActivation = true;
                m_HeldServerLoad = null;
            }
            m_ClientStartedSynchronize = false;
            yield return base.OnTearDown();
        }

        [UnityTest]
        public IEnumerator LateJoinDuringAdditiveSceneLoad()
        {
            var authoritySceneManager = GetAuthorityNetworkManager().SceneManager;
            // The integration test framework does some extra validation that stops this case from working
            // Turn off that additional validation.
            authoritySceneManager.ExcludeSceneFromSychronization = null;

            authoritySceneManager.OnSceneEvent += StopLoadingSceneEvent;
            // Start the server load and hold it before scene activation
            var status = authoritySceneManager.LoadScene(k_SceneToLoad, LoadSceneMode.Additive);
            Assert.AreEqual(SceneEventProgressStatus.Started, status, $"Failed to start loading {k_SceneToLoad}: {status}");

            yield return WaitForConditionOrTimeOut(() => m_HeldServerLoad != null);
            AssertOnTimeout($"Server never started loading {k_SceneToLoad}!");
            Assert.That(m_HeldServerLoad.isDone, Is.False, $"Server should not load {k_SceneToLoad}!");

            authoritySceneManager.OnSceneEvent -= StopLoadingSceneEvent;

            // Connect a client so it is approved and synchronized while the server load is in flight
            var client = CreateNewClient();
            yield return StartClient(client, false);

            // Wait until the client has received the synchronization data from the server
            m_ClientStartedSynchronize = false;
            client.SceneManager.OnSceneEvent += SynchronizeStartedEvent;

            yield return WaitForConditionOrTimeOut(() => m_ClientStartedSynchronize);
            AssertOnTimeout($"Client-{client.LocalClientId} did not start synchronizing!");
            client.SceneManager.OnSceneEvent -= SynchronizeStartedEvent;

            // Tell the authority to finish loading its scene
            m_HeldServerLoad.allowSceneActivation = true;

            // Now we can wait for the client to finish connecting
            yield return WaitForClientsConnectedOrTimeOut();
            AssertOnTimeout($"Timed out waiting for Client-{client.LocalClientId} to finish connecting!");

            // Wait for the server and the client to both load the scene
            yield return WaitForSceneLoadedOrTimeout(k_SceneToLoad);
            AssertOnTimeout("Timed out while loading the scene!");

            // We're trying to catch the client loading the scene multiple times
            // Wait for a moment for any pending scene loads to finish processing.
            yield return new WaitForSeconds(0.1f);

            // Check that the engine has exactly the correct number of scenes loaded (no partly loaded scenes).
            var count = 0;
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.name == k_SceneToLoad)
                {
                    count++;
                }
            }
            Assert.That(count, Is.EqualTo(m_NetworkManagers.Length));
        }
    }
}
