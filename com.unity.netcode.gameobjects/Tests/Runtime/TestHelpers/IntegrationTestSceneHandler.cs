using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Unity.Netcode.TestHelpers.Runtime
{
    /// <summary>
    /// The default SceneManagerHandler used for all NetcodeIntegrationTest derived children.
    /// This enables clients to load scenes within the same scene hierarchy during integration
    /// testing.
    /// </summary>
    internal class IntegrationTestSceneHandler : ISceneManagerHandler
    {
        private readonly Scene m_InvalidScene = new();

        private struct SceneEntry
        {
            public bool IsAssigned;
            public Scene Scene;
        }

        public bool IsIntegrationTest() { return true; }

        internal NetworkManager NetworkManager;

        /// Store of scene information as relevant for <see cref="NetworkManager"/>
        private readonly SceneStore m_LocalSceneStore = new();

        public static bool VerboseDebugMode;

        internal static void VerboseDebug(string message)
        {
            if (VerboseDebugMode)
            {
                Debug.Log(message);
            }
        }

        /// <summary>
        /// Handles some pre-spawn processing of in-scene placed NetworkObjects.
        /// Makes sure that each in-scene placed NetworkObject has an
        /// ObjectIdentifier component if one is not assigned to it or its
        /// children.
        /// </summary>
        /// <param name="scene">the scenes that was just loaded</param>
        private static void ProcessInSceneObjects(Scene scene)
        {
            // Get all in-scene placed NetworkObjects that were instantiated when this scene loaded
            foreach (var sceneObject in FindObjects.FromSceneByType<NetworkObject>(scene, false))
            {
                if (sceneObject.InScenePlaced && sceneObject.GetComponent<ObjectNameIdentifier>() == null)
                {
                    sceneObject.gameObject.AddComponent<ObjectNameIdentifier>();
                }
            }
        }

        public AsyncOperation LoadSceneAsync(string sceneName, LoadSceneMode loadSceneMode, SceneEventProgress sceneEventProgress)
        {
            var asyncOperation = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive);
            if (asyncOperation == null)
            {
                Debug.LogWarning($"Failed to load scene {sceneName}!");
                return null;
            }

            // Grab the most recently created scene in the SceneManager.
            // This will be the scene we just started loading.
            var scene = SceneManager.GetSceneAt(SceneManager.sceneCount - 1);
            asyncOperation.completed += (_) =>
            {
                ProcessInSceneObjects(scene);
            };

            sceneEventProgress.SetAsyncOperation(asyncOperation);
            m_LocalSceneStore.StartTrackingPendingLoad(scene);
            return asyncOperation;
        }

        public AsyncOperation UnloadSceneAsync(Scene scene, SceneEventProgress sceneEventProgress)
        {
            if (!scene.IsValid() || !scene.isLoaded || scene.name.Contains(NetcodeIntegrationTestHelpers.FirstPartOfTestRunnerSceneName))
            {
                return null;
            }

            var asyncOperation = SceneManager.UnloadSceneAsync(scene);
            sceneEventProgress.SetAsyncOperation(asyncOperation);

            return asyncOperation;
        }

        /// <summary>
        /// Replacement callback takes other NetworkManagers into consideration
        /// </summary>
        internal Scene GetAndAddNewlyLoadedSceneByName(string sceneName)
        {
            if (m_LocalSceneStore.TryAssignSceneFromPendingLoads(sceneName, out var sceneLoaded))
            {
                if (NetworkManager.LogLevel == LogLevel.Developer)
                {
                    NetworkLog.LogInfo($"{NetworkManager.name} adding {sceneLoaded.name} with a handle of {sceneLoaded.handle} to its ScenesLoaded.");
                }

                NetworkManager.SceneManager.ScenesLoaded.Add(sceneLoaded.handle, sceneLoaded);
                return sceneLoaded;
            }

            throw new Exception($"Failed to find any loaded scene named {sceneName}!");
        }

        private bool ExcludeSceneFromSynchronizationCheck(Scene scene)
        {
            if (!NetworkManager.SceneManager.ScenesLoaded.ContainsKey(scene.handle) && SceneManager.GetActiveScene().handle != scene.handle)
            {
                return false;
            }
            return true;
        }

        public void ClearSceneTracking()
        {
            // Only clear the local NetworkManager's tracking, other NetworkManagers may still be tracking their own scenes
            m_LocalSceneStore.ClearAllTrackedScenes();
        }

        public void StopTrackingScene(NetworkSceneHandle handle, string name)
        {
            m_LocalSceneStore.StopTracking(handle, name);
        }

        public void StartTrackingScene(Scene scene)
        {
            m_LocalSceneStore.StartTracking(scene, true, NetworkManager);
        }

        private bool HasAvailableLoadedScene(string sceneName)
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.name != sceneName)
                {
                    continue;
                }

                if (!m_LocalSceneStore.IsClaimed(scene.handle))
                {
                    return true;
                }

                if (m_LocalSceneStore.TryGetSceneEntry(scene, out var entry) && !entry.IsAssigned)
                {
                    return true;
                }
            }
            return false;
        }

        public Scene GetSceneFromLoadedScenes(string sceneName)
        {
            if (m_LocalSceneStore.TryAssignSceneFromLoadedScenes(sceneName, out var assignedFromLoaded))
            {
                return assignedFromLoaded;
            }

            // This is tricky since NetworkManager instances share the same scene hierarchy during integration tests.
            // TODO 2023: Determine if there is a better way to associate the active scene for client NetworkManager instances.
            var activeScene = SceneManager.GetActiveScene();

            if (sceneName == activeScene.name && NetworkManager.SceneManager.ClientSynchronizationMode == LoadSceneMode.Additive)
            {
                // For now, just return the current active scene
                // Note: Clients will not be able to synchronize in-scene placed NetworkObjects in an integration test for
                // scenes loaded that have in-scene placed NetworkObjects prior to the clients joining (i.e. there will only
                // ever be one instance of the active scene). To test in-scene placed NetworkObjects and make an integration
                // test loaded scene be the active scene, don't set scene as an active scene on the server side until all
                // clients have connected and loaded the scene.
                return activeScene;
            }
            // If we found nothing return an invalid scene
            return m_InvalidScene;
        }

        public void PopulateLoadedScenes(ref Dictionary<NetworkSceneHandle, Scene> scenesLoaded)
        {
            var sceneCount = SceneManager.sceneCount;
            for (int i = 0; i < sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);

                // Ignore scenes that belong to other NetworkManager instances
                if (m_LocalSceneStore.IsClaimed(scene.handle))
                {
                    continue;
                }

                if (m_LocalSceneStore.StartTracking(scene, false, NetworkManager))
                {
                    scenesLoaded.TryAdd(scene.handle, scene);
                }
                else
                {
                    throw new Exception($"[{NetworkManager.name}][Duplicate Handle] Scene {scene.name} already has scene handle {scene.handle} registered!");
                }
            }
        }

        private readonly HashSet<Scene> m_ScenesToUnload = new();

        /// <summary>
        /// Handles unloading any scenes that might remain on a client that
        /// need to be unloaded.
        /// </summary>
        public void UnloadUnassignedScenes()
        {
            var sceneManager = NetworkManager.SceneManager;
            foreach (var scene in m_LocalSceneStore.UnassignedClaimedScenes())
            {
                if (sceneManager.VerifySceneBeforeUnloading == null || sceneManager.VerifySceneBeforeUnloading.Invoke(scene))
                {
                    m_ScenesToUnload.Add(scene);
                }
            }

            if (m_ScenesToUnload.Count == 0)
            {
                return;
            }

            SceneManager.sceneUnloaded += SceneManager_SceneUnloaded;
            foreach (var sceneToUnload in m_ScenesToUnload)
            {
                SceneManager.UnloadSceneAsync(sceneToUnload);
                // Update the ScenesLoaded when we unload scenes
                sceneManager.ScenesLoaded.Remove(sceneToUnload.handle);
            }
        }

        /// <summary>
        /// Removes the scene entry from the scene name to scene handle table
        /// </summary>
        private void SceneManager_SceneUnloaded(Scene scene)
        {
            if (!m_ScenesToUnload.Remove(scene))
            {
                return;
            }
            m_LocalSceneStore.StopTracking(scene.handle, scene.name);

            if (m_ScenesToUnload.Count == 0)
            {
                SceneManager.sceneUnloaded -= SceneManager_SceneUnloaded;
            }
        }

        /// <summary>
        /// Integration test version that handles migrating dynamically spawned NetworkObjects to
        /// the DDOL when a scene is unloaded
        /// </summary>
        /// <param name="scene">scene being unloaded</param>
        public void MoveObjectsFromSceneToDontDestroyOnLoad(Scene scene)
        {
            var networkManager = NetworkManager;
            // Create a local copy of the spawned objects list since the spawn manager will adjust the list as objects
            // are despawned.
            var distributedAuthority = networkManager.DistributedAuthorityMode;
            foreach (var networkObject in FindObjects.FromSceneByType<NetworkObject>(scene, false))
            {
                if (!networkObject.IsSpawned)
                {
                    continue;
                }

                bool skipPrefab = false;

                foreach (var networkPrefab in networkManager.NetworkConfig.Prefabs.Prefabs)
                {
                    if (networkPrefab.Prefab == null)
                    {
                        continue;
                    }
                    if (networkObject == networkPrefab.Prefab.GetComponent<NetworkObject>())
                    {
                        skipPrefab = true;
                        break;
                    }
                }
                if (skipPrefab)
                {
                    continue;
                }

                // Check to determine if we need to allow destroying a non-authority instance
                if (distributedAuthority && networkObject.DestroyWithScene && !networkObject.HasAuthority)
                {
                    networkObject.DestroyPendingSceneEvent = true;
                }

                // Only NetworkObjects marked to not be destroyed with the scene and are not already in the DDOL are preserved
                if (!networkObject.DestroyWithScene && networkObject.gameObject.scene != networkManager.SceneManager.DontDestroyOnLoadScene)
                {
                    // Only move dynamically spawned NetworkObjects with no parent as the children will follow
                    if (networkObject.gameObject.transform.parent == null && !networkObject.InScenePlaced)
                    {
                        VerboseDebug($"[MoveObjects from {scene.name} | {scene.handle}] Moving {networkObject.gameObject.name} because it is in scene {networkObject.gameObject.scene.name} with DWS = {networkObject.DestroyWithScene}.");
                        Object.DontDestroyOnLoad(networkObject.gameObject);
                    }
                }
                else
                {
                    if (networkObject.HasAuthority && networkObject.NetworkManager == networkManager)
                    {
                        VerboseDebug($"[MoveObjects from {scene.name} | {scene.handle}] Destroying {networkObject.gameObject.name} because it is in scene {networkObject.gameObject.scene.name} with DWS = {networkObject.DestroyWithScene}.");
                        // We know this instance is going to be destroyed (when it receives the destroy object message).
                        // We have to invoke this prior to invoking despawn in order to know that we are de-spawning in
                        // preparation of being destroyed by the SceneManager.
                        networkObject.SetIsDestroying();
                        networkObject.Despawn();
                    }
                    else //For integration testing purposes, migrate remaining into DDOL
                    {
                        if (networkObject.DestroyPendingSceneEvent)
                        {
                            // We know this instance is going to be destroyed (for integration testing we simulate the destroy).
                            // We have to invoke this prior to invoking despawn in order to know that we are de-spawning in
                            // preparation of being destroyed by the SceneManager.
                            networkObject.SetIsDestroying();
                            Object.Destroy(networkObject.gameObject);
                        }
                        else
                        {
                            VerboseDebug($"[MoveObjects from {scene.name} | {scene.handle}] Temporarily migrating {networkObject.gameObject.name} into DDOL to await server destroy message.");
                            // We know this instance is going to be destroyed (when it receives the destroy object message).
                            // We have to invoke this prior to invoking despawn in order to know that we are de-spawning in
                            // preparation of being destroyed by the SceneManager.
                            networkObject.SetIsDestroying();
                            Object.DontDestroyOnLoad(networkObject.gameObject);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Sets the client synchronization mode which impacts whether both the server or client take into consideration scenes loaded before
        /// starting the <see cref="NetworkManager"/>.
        /// </summary>
        /// <remarks>
        /// <see cref="LoadSceneMode.Single"/>: Does not take preloaded scenes into consideration
        /// <see cref="LoadSceneMode.Single"/>: Does take preloaded scenes into consideration
        /// </remarks>
        /// <param name="mode"><see cref="LoadSceneMode.Single"/> or <see cref="LoadSceneMode.Additive"/></param>
        public void SetClientSynchronizationMode(LoadSceneMode mode)
        {
            var sceneManager = NetworkManager.SceneManager;

            // In client-server, we don't let client's set this value.
            // In dsitributed authority, since session owner can be promoted clients can set this value
            if (!NetworkManager.DistributedAuthorityMode && !NetworkManager.IsServer)
            {
                if (NetworkLog.CurrentLogLevel <= LogLevel.Normal)
                {
                    NetworkLog.LogWarning("Clients should not set this value as it is automatically synchronized with the server's setting!");
                }
                return;
            }

            if (!NetworkManager.DistributedAuthorityMode && NetworkManager.ConnectedClientsIds.Count > (NetworkManager.IsHost ? 1 : 0) && sceneManager.ClientSynchronizationMode != mode)
            {
                if (NetworkLog.CurrentLogLevel <= LogLevel.Normal)
                {
                    NetworkLog.LogWarning("Server is changing client synchronization mode after clients have been synchronized! It is recommended to do this before clients are connected!");
                }
            }

            // For additive client synchronization, we take into consideration scenes
            // already loaded.
            if (mode == LoadSceneMode.Additive)
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);

                    // Ignore scenes that belong to other NetworkManager instances
                    if (!HasAvailableLoadedScene(scene.name))
                    {
                        continue;
                    }

                    // If using scene verification
                    if (sceneManager.VerifySceneBeforeLoading != null)
                    {
                        // Determine if we should take this scene into consideration
                        if (!sceneManager.VerifySceneBeforeLoading.Invoke(scene.buildIndex, scene.name, LoadSceneMode.Additive))
                        {
                            continue;
                        }
                    }

                    // If the scene is not already in the ScenesLoaded list, then add it
                    if (sceneManager.ScenesLoaded.TryAdd(scene.handle, scene))
                    {
                        StartTrackingScene(scene);
                    }
                }
            }
            // Set the client synchronization mode
            sceneManager.ClientSynchronizationMode = mode;
        }

        /// <summary>
        /// Handles determining if a client should attempt to load a scene during synchronization.
        /// </summary>
        /// <param name="sceneName">name of the scene to be loaded</param>
        /// <param name="isPrimaryScene">when in client synchronization mode single, this determines if the scene is the primary active scene</param>
        /// <param name="clientSynchronizationMode">the current client synchronization mode</param>
        /// <returns></returns>
        public bool ClientShouldPassThrough(string sceneName, bool isPrimaryScene, LoadSceneMode clientSynchronizationMode)
        {
            var shouldPassThrough = false;
            if (clientSynchronizationMode != LoadSceneMode.Single)
            {
                shouldPassThrough = HasAvailableLoadedScene(sceneName);
            }
            var activeScene = SceneManager.GetActiveScene();

            // If shouldPassThrough is not yet true and the scene to be loaded is the currently active scene
            if (!shouldPassThrough && sceneName == activeScene.name)
            {
                // In additive client synchronization mode we always pass through.
                // Unlike the default behavior(i.e. DefaultSceneManagerHandler), for integration testing we always return false
                // if it is the active scene and the client synchronization mode is LoadSceneMode.Single because the client should
                // load the active scene additively for this NetworkManager instance (i.e. can't have multiple active scenes).
                if (clientSynchronizationMode == LoadSceneMode.Additive)
                {
                    // don't try to reload this scene and pass through to post load processing.
                    shouldPassThrough = true;
                }
            }
            return shouldPassThrough;
        }

        /// <summary>
        /// Constructor now must take NetworkManager
        /// </summary>
        public IntegrationTestSceneHandler(NetworkManager networkManager)
        {
            networkManager.SceneManager.OverrideGetAndAddNewlyLoadedSceneByName = GetAndAddNewlyLoadedSceneByName;
            networkManager.SceneManager.ExcludeSceneFromSychronization = ExcludeSceneFromSynchronizationCheck;
            NetworkManager = networkManager;
        }

        public static void ClearAllClaims()
        {
            SceneStore.ClearAll();
        }

        private class SceneStore
        {
            private readonly Dictionary<string, Dictionary<NetworkSceneHandle, SceneEntry>> m_SceneNameToSceneHandles = new();

            /// Temporary store of in-process scene loads
            /// Performant as a list as there should rarely be multiple simultaneous scene loads
            private readonly List<Scene> m_InProcessSceneLoads = new();

            // Static HashSet to track which SceneHandles have already been claimed by other NetworkManager instances
            private static readonly HashSet<NetworkSceneHandle> k_ClaimedSceneHandles = new();

            public bool IsClaimed(NetworkSceneHandle handle)
            {
                return k_ClaimedSceneHandles.Contains(handle);
            }

            public bool TryGetSceneEntry(Scene scene, out SceneEntry sceneEntry)
            {
                if (m_SceneNameToSceneHandles.TryGetValue(scene.name, out var handles))
                {
                    if (handles.TryGetValue(scene.handle, out sceneEntry))
                    {
                        return true;
                    }
                }

                sceneEntry = default;
                return false;
            }

            public bool StartTracking(Scene scene, bool isAssigned, NetworkManager manager = null)
            {
                if (!k_ClaimedSceneHandles.Add(scene.handle))
                {
                    Debug.LogWarning($"[SceneHandle: {scene.handle}][Client-{manager?.LocalClientId}] Attempting to add duplicated tracking!");
                    return false;
                }

                if (!m_SceneNameToSceneHandles.TryGetValue(scene.name, out var handles))
                {
                    handles = new Dictionary<NetworkSceneHandle, SceneEntry>();
                    m_SceneNameToSceneHandles.Add(scene.name, handles);
                }

                if (!handles.ContainsKey(scene.handle))
                {
                    var sceneEntry = new SceneEntry()
                    {
                        IsAssigned = isAssigned,
                        Scene = scene
                    };
                    handles.Add(scene.handle, sceneEntry);
                    return true;
                }

                return false;
            }

            public void StopTracking(NetworkSceneHandle handle, string sceneName)
            {
                if (m_SceneNameToSceneHandles.TryGetValue(sceneName, out var handles))
                {
                    handles.Remove(handle);
                    if (handles.Count == 0)
                    {
                        m_SceneNameToSceneHandles.Remove(sceneName);
                    }

                    k_ClaimedSceneHandles.Remove(handle);
                }
            }

            public bool TryAssignSceneFromLoadedScenes(string sceneName, out Scene assignedScene)
            {
                assignedScene = default;
                if (!m_SceneNameToSceneHandles.TryGetValue(sceneName, out var handles))
                {
                    return false;
                }

                foreach (var sceneHandleEntry in handles)
                {
                    if (!sceneHandleEntry.Value.IsAssigned)
                    {
                        var sceneEntry = sceneHandleEntry.Value;
                        sceneEntry.IsAssigned = true;
                        handles[sceneHandleEntry.Key] = sceneEntry;
                        assignedScene = sceneEntry.Scene;
                        return true;
                    }
                }
                return false;
            }

            public void StartTrackingPendingLoad(Scene scene)
            {
                m_InProcessSceneLoads.Add(scene);
                StartTracking(scene, true);
            }

            public bool TryAssignSceneFromPendingLoads(string sceneName, out Scene loadedScene)
            {
                for (int i = 0; i < m_InProcessSceneLoads.Count; i++)
                {
                    loadedScene = m_InProcessSceneLoads[i];
                    if (loadedScene.name != sceneName || !loadedScene.isLoaded)
                    {
                        continue;
                    }

                    m_InProcessSceneLoads.RemoveAt(i);
                    return true;
                }

                loadedScene = default;
                return false;
            }

            public IEnumerable<Scene> UnassignedClaimedScenes()
            {
                foreach (var sceneHandle in m_SceneNameToSceneHandles.Values)
                {
                    foreach (var sceneEntry in sceneHandle.Values)
                    {
                        if (!sceneEntry.IsAssigned)
                        {
                            yield return sceneEntry.Scene;
                        }
                    }
                }
            }

            public void ClearAllTrackedScenes()
            {
                foreach (var trackedHandles in m_SceneNameToSceneHandles.Values)
                {
                    foreach (var sceneHandle in trackedHandles.Keys)
                    {
                        k_ClaimedSceneHandles.Remove(sceneHandle);
                    }
                }
                m_SceneNameToSceneHandles.Clear();
                m_InProcessSceneLoads.Clear();
            }

            public static void ClearAll()
            {
                k_ClaimedSceneHandles.Clear();
            }
        }
    }
}
