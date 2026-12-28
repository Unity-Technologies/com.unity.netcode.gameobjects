using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Unity.Netcode
{
    /// <summary>
    /// Used to override the LoadSceneAsync and UnloadSceneAsync methods called
    /// within the NetworkSceneManager.
    /// </summary>
    internal interface ISceneManagerHandler
    {
        public AsyncOperation LoadSceneAsync(string sceneName, LoadSceneMode loadSceneMode, SceneEventProgress sceneEventProgress);

        public AsyncOperation UnloadSceneAsync(Scene scene, SceneEventProgress sceneEventProgress);

        public void PopulateLoadedScenes(ref Dictionary<NetworkSceneHandle, Scene> scenesLoaded);
        public Scene GetSceneFromLoadedScenes(string sceneName);

        public void StopTrackingScene(NetworkSceneHandle handle, string name);

        public void StartTrackingScene(Scene scene);

        public void ClearSceneTracking();

        public void UnloadUnassignedScenes();

        public void MoveObjectsFromSceneToDontDestroyOnLoad(Scene scene);

        public void SetClientSynchronizationMode(LoadSceneMode mode);

        public bool ClientShouldPassThrough(string sceneName, bool isPrimaryScene, LoadSceneMode clientSynchronizationMode);

        public bool IsIntegrationTest();
    }
}
