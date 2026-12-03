using Unity.Netcode.Logging;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

#if UNITY_7000_0_OR_NEWER
using UnityEditor.Build.Content;
#endif

namespace Unity.Netcode.GameObjects.Editor
{
    /// <summary>
    /// A build scene callback that sets the <see cref
    /// "NetworkObject.InScenePlaced"/> property to true for all <see cref="NetworkObject"/>s in the scene.
    /// Ensures that InScenePlaced is always true for all objects in the scene.
    /// </summary>
    /// <remarks>
    /// This will always run as a scene is loaded in playmode or while processed for a player build.
    /// </remarks>
#if UNITY_7000_0_OR_NEWER
    internal class SetInScenePlaced : AssetPostprocessor
    {
        public override uint GetVersion() => 1;

        public override int GetPostprocessOrder() => 0;

        void OnProcessScene(Scene scene, SceneImportContext sceneImportContext)
        {
            InScenePlaceChecks.ReportSceneIssues(scene, sceneImportContext.awakeDidRun);
        }
    }
#else
    internal class SetInScenePlaced : IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            InScenePlaceChecks.ReportSceneIssues(scene, Application.isPlaying);
        }
    }
#endif

    internal static class InScenePlaceChecks
    {
        public static void ReportSceneIssues(Scene scene, bool hasAwakeRun)
        {
            var log = new ContextualLogger();
            log.AddInfo(scene.name, scene.handle);
            foreach (var networkObject in FindObjects.FromSceneByType<NetworkObject>(scene, true))
            {
                // Trap for users just creating things during runtime where this will be zero.
                if (networkObject.GlobalObjectIdHash == 0)
                {
                    log.Warning(new Context(LogLevel.Developer, $"{nameof(NetworkObject)}'s GlobalObjectIdHash value is zero! Runtime creating of {nameof(NetworkObject)}s is not supported. Skipping processing.").AddNetworkObject(networkObject));
                    continue;
                }
                if (networkObject.SceneOrigin.IsValid() && networkObject.SceneOrigin.handle != scene.handle)
                {
                    log.Warning(new Context(LogLevel.Developer, $"{nameof(NetworkObject)}'s SceneOrigin doesn't match current scene being processed! Skipping processing.").AddInfo("SceneOrigin", networkObject.SceneOriginHandle).AddNetworkObject(networkObject));
                    continue;
                }

                if (networkObject.HasBeenSpawned)
                {
                    log.Error(new Context(LogLevel.Normal, $"Processing {nameof(NetworkObject)} that has already been spawned! This should not be possible. Skipping processing.").AddNetworkObject(networkObject));
                    continue;
                }

                // If already marked, do nothing.
                if (networkObject.InScenePlaced)
                {
                    continue;
                }

                networkObject.InScenePlaced = true;
                // Mark that awake has run so this could have been a dynamically instantiated object.
                networkObject.InScenePlacedPostProcessorMarkedDuringRuntime = hasAwakeRun;
            }
        }
    }

    /// <summary>
    /// Gives in-scene placed <see cref="NetworkObject"/>s the scene id they missed, when their scene is saved.
    /// </summary>
    /// <remarks>
    /// NetworkObject.OnValidate can only generate the GlobalObjectIdHash once the scene has an asset path, and a
    /// later revalidation of a scene object doesn't mark the scene dirty. So a NetworkObject added to a new scene (by
    /// an editor script, for instance) and saved with it keeps the id it had before: 0 for a plain NetworkObject,
    /// the prefab asset's id for a prefab instance. The saved file then holds an object that never spawns, or
    /// several instances that share one id. After each save, this regenerates those ids and saves the scene again;
    /// for a save as copy, it repairs the copy, since the scene in memory isn't the one that was written.
    /// </remarks>
    [InitializeOnLoad]
    internal static class InSceneNetworkObjectIdRepair
    {
        private static bool s_Saving;

        /// <summary>The path each scene is being saved to, when it has objects that need an id.</summary>
        private static readonly System.Collections.Generic.Dictionary<Scene, string> s_PendingSaves = new System.Collections.Generic.Dictionary<Scene, string>();

        static InSceneNetworkObjectIdRepair()
        {
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSaving;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaved += OnSceneSaved;
        }

        /// <summary>
        /// True when an in-scene NetworkObject has no scene id of its own: 0, or for a prefab instance the id of the
        /// prefab asset it was instantiated from.
        /// </summary>
        internal static bool NeedsSceneId(NetworkObject networkObject)
        {
            return networkObject.GlobalObjectIdHash == 0
                || (networkObject.GlobalObjectIdHash == SourcePrefabId(networkObject) && !IsEditedPrefab(networkObject));
        }

        /// <summary>The GlobalObjectIdHash of the prefab asset a prefab instance comes from; 0 for other objects.</summary>
        internal static uint SourcePrefabId(NetworkObject networkObject)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(networkObject))
            {
                return 0;
            }
            var source = PrefabUtility.GetCorrespondingObjectFromSource(networkObject);
            return source != null ? source.GlobalObjectIdHash : 0;
        }

        /// <summary>A prefab open in prefab mode deliberately carries its asset's id.</summary>
        private static bool IsEditedPrefab(NetworkObject networkObject)
        {
            return UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(networkObject.gameObject) != null;
        }

        /// <summary>Regenerates the id of each NetworkObject in the scene that has none of its own; returns how many now have one.</summary>
        internal static int Repair(Scene scene)
        {
            var repaired = 0;
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(scene.path))
            {
                return repaired;
            }
            foreach (var networkObject in FindObjects.FromSceneByType<NetworkObject>(scene, true))
            {
                if (!NeedsSceneId(networkObject))
                {
                    continue;
                }
                networkObject.OnValidate();
                RecordInstanceId(networkObject);
                if (!NeedsSceneId(networkObject))
                {
                    repaired++;
                }
            }
            return repaired;
        }

        /// <summary>
        /// OnValidate records the id as a prefab override, and the source prefab's id, only for objects it marks
        /// in-scene placed, which needs the scene in the build list. Without the override, the saved instance would
        /// still read the prefab's id. Without the source id, a session with scene management off would send the new
        /// scene id, which clients can't find among the registered prefabs.
        /// </summary>
        private static void RecordInstanceId(NetworkObject networkObject)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(networkObject))
            {
                return;
            }
            if (networkObject.InScenePlacedSourceGlobalObjectIdHash == 0)
            {
                networkObject.InScenePlacedSourceGlobalObjectIdHash = SourcePrefabId(networkObject);
            }
            PrefabUtility.RecordPrefabInstancePropertyModifications(networkObject);
        }

        private static bool HasObjectsNeedingIds(Scene scene)
        {
            foreach (var networkObject in FindObjects.FromSceneByType<NetworkObject>(scene, true))
            {
                if (NeedsSceneId(networkObject))
                {
                    return true;
                }
            }
            return false;
        }

        private static void OnSceneSaving(Scene scene, string path)
        {
            if (s_Saving || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }
            if (HasObjectsNeedingIds(scene))
            {
                s_PendingSaves[scene] = path;
            }
            else
            {
                s_PendingSaves.Remove(scene);
            }
        }

        private static void OnSceneSaved(Scene scene)
        {
            if (s_Saving || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }
            if (!s_PendingSaves.TryGetValue(scene, out var savedTo))
            {
                return;
            }
            s_PendingSaves.Remove(scene);
            s_Saving = true;
            try
            {
                if (!string.IsNullOrEmpty(savedTo) && !PathsMatch(savedTo, scene.path))
                {
                    RepairCopy(savedTo);
                }
                else if (Repair(scene) > 0)
                {
                    UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
                    UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
                }
            }
            finally
            {
                s_Saving = false;
            }
        }

        private static bool PathsMatch(string a, string b)
        {
            return string.Equals(a?.Replace('\\', '/'), b?.Replace('\\', '/'), System.StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// A save as copy wrote the scene to <paramref name="path"/> while the scene in memory kept its own path (or
        /// none). Loading the copy gives its objects their ids in memory only, so open it, record the ids, and save it.
        /// If a scene at that path is already open, its contents in memory are not what was just written, and saving
        /// it would overwrite the copy; leave the file alone and say how to fix it.
        /// </summary>
        private static void RepairCopy(string path)
        {
            var loaded = SceneManager.GetSceneByPath(path);
            if (loaded.IsValid() && loaded.isLoaded)
            {
                Debug.LogWarning($"[Netcode] Didn't give the {nameof(NetworkObject)}s in the copy at {path} their network ids, because a scene at that path is open. Close it, reopen {path}, mark it dirty and save it.");
                return;
            }
            var copy = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
            try
            {
                foreach (var networkObject in FindObjects.FromSceneByType<NetworkObject>(copy, true))
                {
                    networkObject.OnValidate();
                    RecordInstanceId(networkObject);
                }
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(copy);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(copy);
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.CloseScene(copy, true);
            }
        }
    }

    /// <summary>
    /// An <see cref="AssetPostprocessor"/> that sets the <see cref="NetworkObject.InScenePlaced"/> property to false for all <see cref="NetworkObject"/>s in prefabs.
    /// Ensures that InScenePlaced is always false for all prefab objects.
    /// This is important because when a prefab is instantiated in the scene, it should be treated as a dynamically spawned object.
    /// </summary>
    internal class InScenePlacedPrefabBuilder : AssetPostprocessor
    {
        public void OnPostprocessPrefab(GameObject root)
        {
            var networkObjects = root.GetComponentsInChildren<NetworkObject>(true);
            foreach (var networkObject in networkObjects)
            {
                networkObject.InScenePlaced = false;
            }
        }
    }
}
