using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Unity.Netcode.Components;
using Unity.Netcode.Logging;
using Unity.Netcode.Runtime;

#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif
using UnityEngine;
using UnityEngine.SceneManagement;



namespace Unity.Netcode
{
    /// <summary>
    /// A component used to identify that a GameObject in the network
    /// </summary>
    [AddComponentMenu("Netcode/Network Object", -99)]
    [DisallowMultipleComponent]
    [HelpURL(HelpUrls.NetworkObject)]
    public sealed class NetworkObject : MonoBehaviour
    {
        [HideInInspector]
        [SerializeField]
        internal uint GlobalObjectIdHash;

        /// <summary>
        /// Used to track the source GlobalObjectIdHash value of the associated network prefab.
        /// When an override exists or it is in-scene placed, GlobalObjectIdHash and PrefabGlobalObjectIdHash
        /// will be different. The PrefabGlobalObjectIdHash value is what is used when sending a <see cref="CreateObjectMessage"/>.
        /// </summary>
        internal uint PrefabGlobalObjectIdHash;

        /// <summary>
        /// This is the source prefab of an in-scene placed NetworkObject. This is not set for in-scene
        /// placd NetworkObjects that are not prefab instances, dynamically spawned prefab instances,
        /// or for network prefab assets.
        /// </summary>
        [HideInInspector]
        [SerializeField]
        internal uint InScenePlacedSourceGlobalObjectIdHash;

        /// <summary>
        /// Gets the Prefab Hash Id of this object if the object is registerd as a prefab otherwise it returns 0
        /// </summary>
        [HideInInspector]
        public uint PrefabIdHash
        {
            get
            {
                return GlobalObjectIdHash;
            }
        }

        /// <summary>
        /// InstantiationData sent during the instantiation process.
        /// Available to read as T parameter to  <see cref="NetworkPrefabInstanceHandlerWithData{T}.Instantiate(ulong, Vector3, Quaternion, T)"/> for custom handling by user code.
        /// </summary>
        internal byte[] InstantiationData;

        /// <summary>
        /// All <see cref="NetworkTransform"/> component instances associated with a <see cref="NetworkObject"/> component instance.
        /// </summary>
        /// <remarks>
        /// When parented, all child <see cref="NetworkTransform"/> component instances under a <see cref="NetworkObject"/> component instance that do not have
        /// another <see cref="NetworkObject"/> component instance will be associated with the initial component instance. This list does not contain any parented
        /// children <see cref="NetworkObject"/> instances with one or more <see cref="NetworkTransform"/> component instance(s).
        /// </remarks>
        public List<NetworkTransform> NetworkTransforms { get; private set; }

        /// <summary>
        /// Set to true if this instance is the original/first instance created and spawned which
        /// means the <see cref="CreateObjectMessage"/> was generated from this instance and sent
        /// to all other clients.
        ///
        /// Client-Server: This will be true for all instances on the server or host.
        /// Distributed Authority: This will be true on the client that created the first instance
        /// and spawned it (even if spawning with ownership being assigned to a different client).
        /// </summary>
        internal bool IsSpawnAuthority;

#if COM_UNITY_MODULES_PHYSICS || COM_UNITY_MODULES_PHYSICS2D
        /// <summary>
        /// All <see cref="NetworkRigidbodyBase"></see> component instances associated with a <see cref="NetworkObject"/> component instance.
        /// NOTE: This is only available if a physics package is included. If not, then this will not be available!
        /// </summary>
        /// <remarks>
        /// When parented, all child <see cref="NetworkRigidbodyBase"/> component instances under a <see cref="NetworkObject"/> component instance that do not have
        /// another <see cref="NetworkObject"/> component instance will be associated with the initial component instance. This list does not contain any parented
        /// child <see cref="NetworkObject"/> instances with one or more <see cref="NetworkTransform"/> component instance(s).
        /// </remarks>
        public List<NetworkRigidbodyBase> NetworkRigidbodies { get; private set; }
#endif
        /// <summary>
        /// The current parent <see cref="NetworkObject"/> component instance to this <see cref="NetworkObject"/> component instance. When there is no parent then
        /// this will be <see cref="null"/>.
        /// </summary>
        public NetworkObject CurrentParent { get; private set; }

        private int m_SpawnCount;
        internal bool HasBeenSpawned => m_SpawnCount > 0;

#if UNITY_EDITOR
        private const string k_GlobalIdTemplate = "GlobalObjectId_V1-{0}-{1}-{2}-{3}";

        /// <summary>
        /// Object Types <see href="https://docs.unity3d.com/ScriptReference/GlobalObjectId.html"/>
        /// Parameter 0 of <see cref="k_GlobalIdTemplate"/>
        /// </summary>
        // 0 = Null (when considered a null object type we can ignore)
        // 1 = Imported Asset
        // 2 = Scene Object
        // 3 = Source Asset.
        private const int k_NullObjectType = 0;
        private const int k_ImportedAssetObjectType = 1;
        private const int k_SceneObjectType = 2;
        private const int k_SourceAssetObjectType = 3;

        // Used to track any InContext or InIsolation prefab being edited.
        private static PrefabStage s_PrefabStage;
        // The network prefab asset that the edit mode scene has created an instance of (s_PrefabInstance).
        private static NetworkObject s_PrefabAsset;
        // The InContext or InIsolation edit mode network prefab scene instance of the prefab asset (s_PrefabAsset).
        private static NetworkObject s_PrefabInstance;

        [ContextMenu("Refresh In-Scene Prefab Instances")]
        internal void RefreshAllPrefabInstances()
        {
            var instanceGlobalId = GlobalObjectId.GetGlobalObjectIdSlow(this);
            // Assign the currently selected instance to be updated
            NetworkObjectRefreshTool.PrefabNetworkObject = this;
            if (!PrefabUtility.IsPartOfAnyPrefab(this) || instanceGlobalId.identifierType != k_ImportedAssetObjectType)
            {
                EditorUtility.DisplayDialog("Network Prefab Assets Only", "This action can only be performed on a network prefab asset.", "Ok");
                return;
            }

            // Handle updating the currently active scene
            NetworkObjectRefreshTool.ProcessActiveScene();

            // Refresh all build settings scenes
            var activeScene = SceneManager.GetActiveScene();
            foreach (var editorScene in EditorBuildSettings.scenes)
            {
                // skip disabled scenes and the currently active scene
                if (!editorScene.enabled || activeScene.path == editorScene.path)
                {
                    continue;
                }
                // Add the scene to be processed
                NetworkObjectRefreshTool.ProcessScene(editorScene.path, true);
            }

            // Process all added scenes
            NetworkObjectRefreshTool.ProcessScenes();
        }

        /// <summary>
        /// Register for <see cref="PrefabStage"/> opened and closing event notifications.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void OnApplicationStart()
        {
            PrefabStage.prefabStageOpened -= PrefabStageOpened;
            PrefabStage.prefabStageOpened += PrefabStageOpened;
            PrefabStage.prefabStageClosing -= PrefabStageClosing;
            PrefabStage.prefabStageClosing += PrefabStageClosing;
        }

        private static void PrefabStageClosing(PrefabStage prefabStage)
        {
            // If domain reloading is enabled, then this will be null when we return from playmode.
            if (s_PrefabStage == null)
            {
                // Determine if we have a network prefab opened in edit mode or not.
                CheckPrefabStage(prefabStage);
            }

            s_PrefabStage = null;
            s_PrefabInstance = null;
            s_PrefabAsset = null;
        }

        private static void PrefabStageOpened(PrefabStage prefabStage)
        {
            // Determine if we have a network prefab opened in edit mode or not.
            CheckPrefabStage(prefabStage);
        }

        /// <summary>
        /// Determines if we have opened a network prefab in edit mode (InContext or InIsolation)
        /// </summary>
        /// <remarks>
        /// InContext: Typically means a are in prefab edit mode for an in-scene placed network prefab instance.
        /// (currently no such thing as a network prefab with nested network prefab instances)
        ///
        /// InIsolation: Typically means we are in prefb edit mode for a prefab asset.
        /// </remarks>
        /// <param name="prefabStage"></param>
        private static void CheckPrefabStage(PrefabStage prefabStage)
        {
            s_PrefabStage = prefabStage;
            s_PrefabInstance = prefabStage.prefabContentsRoot?.GetComponent<NetworkObject>();
            if (s_PrefabInstance)
            {
                // We acquire the source prefab that the prefab edit mode scene instance was instantiated from differently for InContext than InSolation.
                if (s_PrefabStage.mode == PrefabStage.Mode.InContext && s_PrefabStage.openedFromInstanceRoot != null)
                {
                    // This is needed to handle the scenario where a user completely loads a new scene while in an InContext prefab edit mode.
                    try
                    {
                        s_PrefabAsset = s_PrefabStage.openedFromInstanceRoot?.GetComponent<NetworkObject>();
                    }
                    catch
                    {
                        s_PrefabAsset = null;
                    }
                }
                else
                {
                    // When editing in InIsolation mode, load the original prefab asset from the provided path.
                    s_PrefabAsset = AssetDatabase.LoadAssetAtPath<NetworkObject>(s_PrefabStage.assetPath);
                }

                if (s_PrefabAsset && s_PrefabInstance.GlobalObjectIdHash != s_PrefabAsset.GlobalObjectIdHash)
                {
                    s_PrefabInstance.GlobalObjectIdHash = s_PrefabAsset.GlobalObjectIdHash;
                    // For InContext mode, we don't want to record these modifications (the in-scene GlobalObjectIdHash is serialized with the scene).
                    if (s_PrefabStage.mode == PrefabStage.Mode.InIsolation)
                    {
                        PrefabUtility.RecordPrefabInstancePropertyModifications(s_PrefabAsset);
                    }
                }
            }
            else
            {
                s_PrefabStage = null;
                s_PrefabInstance = null;
                s_PrefabAsset = null;
            }
        }

        /// <summary>
        /// GlobalObjectIdHash values are generated during validation.
        /// </summary>
        internal void OnValidate()
        {
            // Always exit early if we are in prefab edit mode and this instance is the
            // prefab instance within the InContext or InIsolation edit scene.
            if (s_PrefabInstance == this)
            {
                return;
            }

            // Do not regenerate GlobalObjectIdHash for NetworkPrefabs while Editor is in play mode.
            if (EditorApplication.isPlaying && !string.IsNullOrEmpty(gameObject.scene.name))
            {
                return;
            }

            // Do not regenerate GlobalObjectIdHash if Editor is transitioning into or out of play mode.
            if (!EditorApplication.isPlaying && EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            // Get a global object identifier for this network prefab.
            var globalId = GlobalObjectId.GetGlobalObjectIdSlow(this);

            // if the identifier type is 0, then don't update the GlobalObjectIdHash.
            if (globalId.identifierType == k_NullObjectType)
            {
                return;
            }

            var oldValue = GlobalObjectIdHash;
            GlobalObjectIdHash = globalId.ToString().Hash32();

            // Always check for in-scene placed to assure any previous version scene assets with in-scene place NetworkObjects gets updated.
            CheckForInScenePlaced();

#if UNIFIED_NETCODE
            UnifiedValidation();
#endif

            // If the GlobalObjectIdHash value changed, then mark the asset dirty.
            if (GlobalObjectIdHash != oldValue)
            {
                // Check if this is an in-scnee placed NetworkObject (Special Case for In-Scene Placed).
                if (InScenePlaced)
                {
                    // Sanity check to make sure this is a scene placed object.
                    if (globalId.identifierType != k_SceneObjectType)
                    {
                        // This should never happen, but in the event it does throw and error.
                        NetworkLog.LogError($"[{gameObject.name}] is detected as an in-scene placed object but its identifier is of type {globalId.identifierType}! **Report this error**");
                    }

                    // If this is a prefab instance, then we want to mark it as having been updated in order for the udpated GlobalObjectIdHash value to be saved.
                    if (PrefabUtility.IsPartOfAnyPrefab(this))
                    {
                        // We must invoke this in order for the modifications to get saved with the scene (does not mark scene as dirty).
                        PrefabUtility.RecordPrefabInstancePropertyModifications(this);
                    }
                }
                else // Otherwise, this is a standard network prefab asset so we just mark it dirty for the AssetDatabase to update it.
                {
                    EditorUtility.SetDirty(this);
                }
            }
        }

        /// <summary>
        /// This checks to see if this NetworkObject is an in-scene placed prefab instance. If so it will
        /// automatically find the source prefab asset's GlobalObjectIdHash value, assign it to
        /// InScenePlacedSourceGlobalObjectIdHash and mark this as being in-scene placed.
        /// </summary>
        /// <remarks>
        /// This NetworkObject is considered an in-scene placed prefab asset instance if it is:
        /// - Part of a prefab
        /// - Within a valid scene that is part of the scenes in build list
        /// (In-scene defined NetworkObjects that are not part of a prefab instance are excluded.)
        /// </remarks>
        private void CheckForInScenePlaced()
        {
            if (gameObject.scene.IsValid() && gameObject.scene.buildIndex >= 0)
            {
                if (PrefabUtility.IsPartOfAnyPrefab(this))
                {
                    var prefab = PrefabUtility.GetCorrespondingObjectFromSource(gameObject);
                    var assetPath = AssetDatabase.GetAssetPath(prefab);
                    var sourceAsset = AssetDatabase.LoadAssetAtPath<NetworkObject>(assetPath);
                    if (sourceAsset != null && sourceAsset.GlobalObjectIdHash != 0 && InScenePlacedSourceGlobalObjectIdHash != sourceAsset.GlobalObjectIdHash)
                    {
                        InScenePlacedSourceGlobalObjectIdHash = sourceAsset.GlobalObjectIdHash;
                        EditorUtility.SetDirty(this);
                    }
                }

                // We go ahead and set this for "typical in-scene placed" usage patterns so this is serialized
                InScenePlaced = true;

                // Default scene migration synchronization to false for in-scene placed NetworkObjects
                SceneMigrationSynchronization = false;

                // Set our disabled in-scene placed flag for spawning initially disabled in-scene placed objects.
                m_InScenePlacedDisabledByDefault = !gameObject.activeInHierarchy;
            }
        }
#endif // UNITY_EDITOR

#if UNIFIED_NETCODE
        [HideInInspector]
        [SerializeField]
        internal GhostObject GhostObject;

        [HideInInspector]
        [SerializeField]
        internal bool HasGhost;

        [HideInInspector]
        [SerializeField]
        internal bool HadBridge;
#if UNITY_EDITOR
        // The update callbacks unsubscribe first so one whose NetworkObject was destroyed doesn't throw every frame.
        private void OnAddNetworkObjectBridge()
        {
            EditorApplication.update -= OnAddNetworkObjectBridge;
            if (this == null)
            {
                return;
            }
            NetworkObjectBridge = gameObject.AddComponent<NetworkObjectBridge>();
            HadBridge = true;
            // Transform synchronization is handled by unified netcode
            SynchronizeTransform = false;
        }

        private void OnRemoveNetworkObjectBridge()
        {
            EditorApplication.update -= OnRemoveNetworkObjectBridge;
            if (this == null)
            {
                return;
            }
            var networkObjectBridge = gameObject.GetComponent<NetworkObjectBridge>();
            if (networkObjectBridge != null)
            {
                DestroyImmediate(networkObjectBridge, true);
            }
            var ghostRigidbodies = gameObject.GetComponentsInChildren<GhostRigidbody>(true);
            for (int i = 0; i < ghostRigidbodies.Length; i++)
            {
                DestroyImmediate(ghostRigidbodies[i], true);
            }

            NetworkObjectBridge = null;
            HadBridge = false;
            HasGhost = false;

            // NGO synchronizes the transform again once the prefab is no longer hybrid
            SynchronizeTransform = true;
        }

        private void OnRemoveGhostObject()
        {
            EditorApplication.update -= OnRemoveGhostObject;
            if (this == null)
            {
                return;
            }
            OnRemoveNetworkObjectBridge();
            DestroyImmediate(GhostObject);
            GhostObject = null;
            HasGhost = false;
        }

        internal void UnifiedValidation()
        {
            NetworkObjectBridge = GetComponent<NetworkObjectBridge>();
            GhostObject = GetComponent<GhostObject>();

            HasGhost = GhostObject != null;
            if (HasGhost)
            {
                //TODO: Needs to be validated once develop-2.0.0 is merged.
                if (InScenePlaced)
                {
                    Debug.LogError($"In-scene placed Hybrid instances are not allowed.");
                    EditorApplication.update -= OnRemoveGhostObject;
                    EditorApplication.update += OnRemoveGhostObject;
                    return;
                }
                else if (NetworkObjectBridge == null)
                {
                    EditorApplication.update -= OnAddNetworkObjectBridge;
                    EditorApplication.update += OnAddNetworkObjectBridge;
                }
            }
            else if (HadBridge && !HasGhost)
            {
                if (NetworkObjectBridge != null)
                {
                    EditorApplication.update -= OnRemoveNetworkObjectBridge;
                    EditorApplication.update += OnRemoveNetworkObjectBridge;
                }
                else
                {
                    HadBridge = false;
                    SynchronizeTransform = true;
                }
            }
        }
#endif

        public void ApplyScale(Vector3 scale)
        {
            if (HasGhost)
            {
                GhostObject.ApplyPostTransformMatrixScale(scale);
            }
        }

        /// <summary>
        /// Returns true when N4E replicates this instance's parent. NGO parenting is disabled for the instance in that case.
        /// </summary>
        internal bool GhostReplicatesParent()
        {
            return HasGhost && GhostObject.ParentReplication;
        }

        private bool WarnIfGhostReplicatesParent(string methodName)
        {
            if (!GhostReplicatesParent())
            {
                return false;
            }
            var networkManager = NetworkManager;
            if (networkManager == null || networkManager.LogLevel <= LogLevel.Normal)
            {
                NetworkLog.LogWarning($"[{name}] {methodName} was ignored. {nameof(GhostObject)}.{nameof(GhostObject.ParentReplication)} is enabled, so " +
                    $"Netcode for Entities replicates the parent of this hybrid instance. Use {nameof(Transform)}.{nameof(Transform.SetParent)} instead.");
            }
            return true;
        }

        /// <summary>
        /// NGO parenting of a hybrid instance only supports worldPositionStays disabled.
        /// </summary>
        /// <remarks>
        /// The ghost replicates its local transform. With worldPositionStays enabled, the authority rebases that local transform when it reparents.
        /// Clients apply the ParentSyncMessage before the snapshot with the rebased values arrives, so the object pops.
        /// </remarks>
        /// <returns>true when the parent change is rejected</returns>
        private bool RejectHybridWorldPositionStays(bool worldPositionStays)
        {
            if (!HasGhost || !worldPositionStays || GhostObject.ParentReplication)
            {
                return false;
            }
            var networkManager = NetworkManager;
            if (networkManager == null || networkManager.LogLevel <= LogLevel.Error)
            {
                NetworkLog.LogError($"[{name}] Hybrid instances can only be parented with worldPositionStays disabled. Use {nameof(TrySetParent)} " +
                    $"or {nameof(TryRemoveParent)} with worldPositionStays set to false, or enable {nameof(GhostObject)}.{nameof(GhostObject.ParentReplication)}.");
            }
            return true;
        }

        // Same tolerances as GhostObject. They are above the error a SetParent round trip leaves behind.
        private const float k_LocalSpaceEpsilon = 1e-4f;
        private const float k_LocalSpaceAngleEpsilon = 0.01f;

        /// <summary>
        /// Returns true when parenting occurred with world position stays set to false.
        /// </summary>
        private bool LocalTransformKeptByParentChange()
        {
            var currentTransform = transform;
            return Vector3.Distance(currentTransform.localPosition, m_LocalPositionBeforeParentChange) <= k_LocalSpaceEpsilon
                && Quaternion.Angle(currentTransform.localRotation, m_LocalRotationBeforeParentChange) <= k_LocalSpaceAngleEpsilon
                && Vector3.Distance(currentTransform.localScale, m_LocalScaleBeforeParentChange) <= k_LocalSpaceEpsilon;
        }

        /// <summary>
        /// Logs a warning when a hybrid instance is parented under a non-hybrid one or vice versa.
        /// </summary>
        private void LogHybridParentingArtifacts(NetworkObject parentObject)
        {
            if (parentObject != null && parentObject.HasGhost != HasGhost)
            {
                NetworkLog.LogWarning($"[{name}] Parented under {parentObject.name}, but only one of them is a hybrid instance. Their transforms are " +
                    $"synchronized and interpolated on different timelines, so the child can jitter relative to its parent while either one moves.");
            }
        }
#endif
        /// <summary>
        /// This is intentionally private since this is a sealed class.
        /// </summary>
        private void Awake()
        {
            SetCachedParent(transform.parent);
            SceneOrigin = gameObject.scene;
        }

        /// <summary>
        /// Used to provide support for initially disabled in-scene placed objects.
        /// This is only ever set on in-scene placed objects that are already disabled
        /// in the scene asset itself.
        /// </summary>
        [HideInInspector]
        [SerializeField]
        private bool m_InScenePlacedDisabledByDefault;

        /// <summary>
        /// Gets the NetworkManager that owns this NetworkObject instance
        /// </summary>
        public NetworkManager NetworkManager => NetworkManagerOwner ? NetworkManagerOwner : NetworkManager.Singleton;

        /// <summary>
        /// Useful to know if we should or should not send a message
        /// </summary>
        internal bool HasRemoteObservers => !(Observers.Count == 0 || (Observers.Contains(NetworkManagerOwner.LocalClientId) && Observers.Count == 1));

        /// <summary>
        /// Distributed Authority Mode Only
        /// When set, NetworkObjects despawned remotely will be delayed until the tick count specified is reached on all non-owner instances.
        /// It will still despawn immediately on the owner-local side.
        /// </summary>
        [HideInInspector]
        public int DeferredDespawnTick;

        /// <summary>
        /// Distributed Authority Mode Only
        /// The delegate handler declaration for <see cref="OnDeferedDespawnComplete"/>.
        /// </summary>
        /// <returns>true (despawn) or false (do not despawn)</returns>
        public delegate bool OnDeferedDespawnCompleteDelegateHandler();

        /// <summary>
        /// If assigned, this callback will be invoked each frame update to determine if a <see cref="NetworkObject"/> that has had its despawn deferred
        /// should despawn. Use this callback to handle scenarios where you might have additional changes in state that could vindicate despawning earlier
        /// than the deferred despawn targeted future network tick.
        /// </summary>
        public OnDeferedDespawnCompleteDelegateHandler OnDeferredDespawnComplete;

        /// <summary>
        /// Distributed Authority Mode Only
        /// When invoked by the authority of the <see cref="NetworkObject"/>, this will locally despawn the <see cref="NetworkObject"/> while
        /// sending a delayed despawn to all non-authority instances. The tick offset + the authority's current known network tick (ServerTime.Tick)
        /// is when non-authority instances will despawn this <see cref="NetworkObject"/> instance.
        /// </summary>
        /// <param name="tickOffset">The number of ticks from the authority's currently known <see cref="NetworkManager.ServerTime.Tick"/> to delay the despawn.</param>
        /// <param name="destroy">Defaults to true, determines whether the <see cref="NetworkObject"/> will be destroyed.</param>
        public void DeferDespawn(int tickOffset, bool destroy = true)
        {
            // Ensure we log the DAMode message first as locking ownership is not allowed if not DA so the DA message is the most relevant.
            if (!NetworkManager.DistributedAuthorityMode)
            {
                if (NetworkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogErrorServer($"[{name}] This method is only available in distributed authority mode.");
                }

                return;
            }

            if (!IsSpawned)
            {
                if (NetworkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogErrorServer($"[{name}] Cannot defer despawn while not spawned.");
                }

                return;
            }

            if (!m_HasAuthority)
            {
                if (NetworkManagerOwner.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogErrorServer($"[{name}] Only the authority can invoke {nameof(DeferDespawn)} and local Client-{NetworkManagerOwner.LocalClientId} is not the authority of {name}!");
                }
                return;
            }

            // Apply the relative tick offset for when this NetworkObject should be despawned on
            // non-authoritative instances.
            DeferredDespawnTick = NetworkManagerOwner.ServerTime.Tick + tickOffset;

            var connectionManager = NetworkManagerOwner.ConnectionManager;

            foreach (var behaviour in ChildNetworkBehaviours.Values)
            {
                behaviour.PreVariableUpdate();
                // Notify all NetworkBehaviours that the authority is performing a deferred despawn.
                // This is when user script would update NetworkVariable states that might be needed
                // for the deferred despawn sequence on non-authoritative instances.
                try
                {
                    behaviour.OnDeferringDespawn(DeferredDespawnTick);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }

            // DAHost handles sending updates to all clients
            if (NetworkManagerOwner.DAHost)
            {
                foreach (var client in connectionManager.ConnectedClientsList)
                {
                    if (!IsNetworkVisibleTo(client.ClientId))
                    {
                        continue;
                    }

                    // Sync just the variables for just the objects this client sees
                    foreach (var behaviour in ChildNetworkBehaviours.Values)
                    {
                        behaviour.NetworkVariableUpdate(client.ClientId);
                    }
                }
            }
            else // Clients just send their deltas to the service or DAHost
            {
                foreach (var behaviour in ChildNetworkBehaviours.Values)
                {
                    behaviour.NetworkVariableUpdate(NetworkManager.ServerClientId);
                }
            }

            // Now despawn the local authority instance
            Despawn(destroy);
        }

        /// <summary>
        /// When enabled, NetworkObject ownership is distributed amongst clients.
        /// To set <see cref="OwnershipStatus.Distributable"/> during runtime, use <see cref="SetOwnershipStatus(OwnershipStatus, bool, OwnershipLockActions)"/>
        /// </summary>
        /// <remarks>
        /// Scenarios of interest:
        /// - If the <see cref="NetworkObject"/> is locked and the current owner is still connected, then it will not be redistributed upon a new client joining.
        /// - If the <see cref="NetworkObject"/> has an ownership request in progress, then it will not be redistributed upon a new client joining.
        /// - If the <see cref="NetworkObject"/> is locked but the owner is not longer connected, then it will be redistributed.
        /// - If the <see cref="NetworkObject"/> has an ownership request in progress but the target client is no longer connected, then it will be redistributed.
        /// </remarks>
        public bool IsOwnershipDistributable => Ownership.HasFlag(OwnershipStatus.Distributable);

        /// <summary>
        /// When true, the <see cref="NetworkObject"/> can only be owned by the current Session Owner.
        /// To set <see cref="OwnershipStatus.SessionOwner"/> during runtime, use  <see cref="ChangeOwnership(ulong)"/> to ensure the session owner owns the object.
        /// Once the session owner owns the object, then use <see cref="SetOwnershipStatus(OwnershipStatus, bool, OwnershipLockActions)"/>.
        /// </summary>
        public bool IsOwnershipSessionOwner => Ownership.HasFlag(OwnershipStatus.SessionOwner);

        /// <summary>
        /// Returns true if the <see cref="NetworkObject"/> is has ownership locked.
        /// When locked, the <see cref="NetworkObject"/> cannot be redistributed nor can it be transferred by another client.
        /// To toggle the ownership loked status during runtime, use <see cref="SetOwnershipLock(bool)"/>.
        /// </summary>
        public bool IsOwnershipLocked => ((OwnershipStatusExtended)Ownership).HasFlag(OwnershipStatusExtended.Locked);

        /// <summary>
        /// When true, the <see cref="NetworkObject"/>'s ownership can be acquired by any non-owner client.
        /// To set <see cref="OwnershipStatus.Transferable"/> during runtime, use <see cref="SetOwnershipStatus(OwnershipStatus, bool, OwnershipLockActions)"/>.
        /// </summary>
        public bool IsOwnershipTransferable => Ownership.HasFlag(OwnershipStatus.Transferable);

        /// <summary>
        /// When true, the <see cref="NetworkObject"/>'s ownership can be acquired through non-owner client requesting ownership.
        /// To set <see cref="OwnershipStatus.Transferable"/> during runtime, use <see cref="SetOwnershipStatus(OwnershipStatus, bool, OwnershipLockActions)"/>
        /// To request ownership, use <see cref="RequestOwnership"/>.
        /// </summary>
        public bool IsOwnershipRequestRequired => Ownership.HasFlag(OwnershipStatus.RequestRequired);

        /// <summary>
        /// When true, the <see cref="NetworkObject"/>'s ownership cannot be acquired because an ownership request is underway.
        /// In order for this status to be applied, the the <see cref="NetworkObject"/> must have the <see cref="OwnershipStatus.RequestRequired"/>
        /// flag set and a non-owner client must have sent a request via <see cref="RequestOwnership"/>.
        /// </summary>
        public bool IsRequestInProgress =>
            ((OwnershipStatusExtended)Ownership).HasFlag(OwnershipStatusExtended.Requested);

        /// <summary>
        /// Determines whether a NetworkObject can be distributed to other clients during
        /// a <see cref="NetworkTopologyTypes.DistributedAuthority"/> session.
        /// </summary>
#if !MULTIPLAYER_SERVICES_SDK_INSTALLED
        [HideInInspector]
#endif
        [SerializeField]
        internal OwnershipStatus Ownership = OwnershipStatus.Distributable;

        /// <summary>
        /// Ownership status flags:
        /// <see cref="None"/>: If nothing is set, then ownership is considered "static" and cannot be redistributed, requested, or transferred (i.e. a Player would have this).
        /// <see cref="Distributable"/>: When set, this instance will be automatically redistributed when a client joins (if not locked or no request is pending) or leaves.
        /// <see cref="Transferable"/>: When set, a non-owner can obtain ownership immediately (without requesting and as long as it is not locked).
        /// <see cref="RequestRequired"/>: When set, a non-owner must request ownership from the owner (will always get locked once ownership is transferred).
        /// <see cref="SessionOwner"/>: When set, only the current session owner may have ownership over this object.
        /// <see cref="All"/>: Used within the inspector view only. When selected it will set the Distributable, Transferable, and RequestRequired flags or if those flags are already set it will select the SessionOwner flag by itself.
        /// </summary>
        // Ranges from 1 to 8 bits
        [Flags]
        public enum OwnershipStatus
        {
            /// <summary>
            ///  When set, this instance will have no permissions (i.e. cannot distribute, transfer, etc).
            /// </summary>
            None = 0,

            /// <summary>
            ///  When set, this instance will be automatically redistributed when a client joins (if not locked or no request is pending) or leaves.
            /// </summary>
            Distributable = 1 << 0,

            /// <summary>
            /// When set, a non-owner can obtain ownership immediately (without requesting and as long as it is not locked).
            /// </summary>
            Transferable = 1 << 1,

            /// <summary>
            /// When set, a non-owner must request ownership from the owner (will always get locked once ownership is transferred).
            /// </summary>
            RequestRequired = 1 << 2,

            /// <summary>
            /// When set, only the current session owner may have ownership over this object.
            /// </summary>
            SessionOwner = 1 << 3,

            /// <summary>
            /// Used within the inspector view only. When selected it will set the Distributable, Transferable, and RequestRequired flags or if those flags are already set it will select the SessionOwner flag by itself.
            /// </summary>
            All = ~0,
        }

        /// <summary>
        /// Intentionally internal
        /// </summary>
        // Ranges from 9 to 16 bits
        [Flags]
        internal enum OwnershipStatusExtended
        {
            // When locked and CanRequest is set, a non-owner can request ownership. If the owner responds by removing the Locked status, then ownership is transferred.
            // If the owner responds by removing the Requested status only, then ownership is denied.
            Requested = (1 << 8),
            Locked = (1 << 9),
        }

        internal bool HasExtendedOwnershipStatus(OwnershipStatusExtended extended)
        {
            var extendedOwnership = (OwnershipStatusExtended)Ownership;
            return extendedOwnership.HasFlag(extended);
        }

        internal void AddOwnershipExtended(OwnershipStatusExtended extended)
        {
            var extendedOwnership = (OwnershipStatusExtended)Ownership;
            extendedOwnership |= extended;
            Ownership = (OwnershipStatus)extendedOwnership;
        }

        internal void RemoveOwnershipExtended(OwnershipStatusExtended extended)
        {
            var extendedOwnership = (OwnershipStatusExtended)Ownership;
            extendedOwnership &= ~extended;
            Ownership = (OwnershipStatus)extendedOwnership;
        }

        /// <summary>
        /// Distributed Authority Only
        /// Locks ownership of a NetworkObject by the current owner.
        /// </summary>
        /// <param name="lockOwnership">defaults to lock (true) or unlock (false)</param>
        /// <returns>true or false depending upon lock operation's success</returns>
        public bool SetOwnershipLock(bool lockOwnership = true)
        {
            // Ensure we log the DAMode message first as locking ownership is not allowed if not DA so the DA message is the most relevant.
            if (!NetworkManager.DistributedAuthorityMode)
            {
                if (NetworkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogErrorServer($"[{name}][Feature Not Allowed In Client-Server Mode] Ownership flags are a distributed authority feature only!");
                }
                return false;
            }

            if (!IsSpawned)
            {
                if (NetworkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogErrorServer($"[{name}][Attempted Lock While not spawned]");
                }

                return false;
            }

            // If we don't have authority exit early
            if (!m_HasAuthority)
            {
                if (NetworkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogWarningServer($"[{name}][Attempted Lock Without Authority] Client-{NetworkManagerOwner.LocalClientId} is trying to lock ownership but does not have authority!");
                }
                return false;
            }

            // If we don't have the Transferable flag set and it is not a player object, then it is the same as having a static lock on ownership
            if (!(IsOwnershipTransferable || IsPlayerObject) || IsOwnershipSessionOwner)
            {
                if (NetworkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogWarning($"[{name}] Trying to add or remove ownership lock on [{name}] which does not have the {nameof(OwnershipStatus.Transferable)} flag set!");
                }
                return false;
            }

            // If we are locking and are already locked or we are unlocking and are already unlocked exit early and return true
            if (!(IsOwnershipLocked ^ lockOwnership))
            {
                return true;
            }

            if (lockOwnership)
            {
                AddOwnershipExtended(OwnershipStatusExtended.Locked);
            }
            else
            {
                RemoveOwnershipExtended(OwnershipStatusExtended.Locked);
            }

            if (IsSpawned)
            {
                SendOwnershipStatusUpdate();
            }

            return true;
        }

        /// <summary>
        /// In the event of an immediate (local instance) failure to change ownership, the following ownership
        /// permission failure status codes will be returned via <see cref="OnOwnershipPermissionsFailure"/>.
        /// <see cref="Locked"/>: The <see cref="NetworkObject"/> is locked and ownership cannot be acquired.
        /// <see cref="RequestRequired"/>: The <see cref="NetworkObject"/> requires an ownership request via <see cref="RequestOwnership"/>.
        /// <see cref="RequestInProgress"/>: The <see cref="NetworkObject"/> is already processing an ownership request and ownership cannot be acquired at this time.
        /// <see cref="NotTransferrable"/>: The <see cref="NetworkObject"/> does not have the <see cref="OwnershipStatus.Transferable"/> flag set and ownership cannot be acquired.
        /// <see cref="SessionOwnerOnly"/>: The <see cref="NetworkObject"/> has the  <see cref="OwnershipStatus.SessionOwner"/> flag set and ownership cannot be acquired.
        /// </summary>
        public enum OwnershipPermissionsFailureStatus
        {
            /// <summary>
            /// The NetworkObject is locked and ownership cannot be acquired
            /// </summary>
            Locked,

            /// <summary>
            /// The NetworkObject requires an ownership request via RequestOwnership
            /// </summary>
            RequestRequired,

            /// <summary>
            /// The NetworkObject is already processing an ownership request and ownership cannot be acquired at this time
            /// </summary>
            RequestInProgress,

            /// <summary>
            /// The NetworkObject does not have the OwnershipStatus.Transferable flag set and ownership cannot be acquired
            /// </summary>
            NotTransferrable,

            /// <summary>
            /// The NetworkObject has the OwnershipStatus.SessionOwner flag set and ownership cannot be acquired
            /// </summary>
            SessionOwnerOnly
        }

        /// <summary>
        /// <see cref="OnOwnershipPermissionsFailure"/>
        /// </summary>
        /// <param name="changeOwnershipFailure">The status indicating why the ownership change failed</param>
        public delegate void OnOwnershipPermissionsFailureDelegateHandler(OwnershipPermissionsFailureStatus changeOwnershipFailure);

        /// <summary>
        /// If there is any callback assigned or subscriptions to this handler, then upon any ownership permissions failure that occurs during
        /// the invocation of <see cref="ChangeOwnership(ulong)"/> will trigger this notification containing an <see cref="OwnershipPermissionsFailureStatus"/>.
        /// </summary>
        public OnOwnershipPermissionsFailureDelegateHandler OnOwnershipPermissionsFailure;


        internal void InvokeOwnershipPermissionsFailure(OwnershipPermissionsFailureStatus failureStatus)
        {
            try
            {
                OnOwnershipPermissionsFailure?.Invoke(failureStatus);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        /// <summary>
        /// Returned by <see cref="RequestOwnership"/> to signify w
        /// <see cref="RequestSent"/>: The request for ownership was sent (does not mean it will be granted, but the request was sent).
        /// <see cref="AlreadyOwner"/>: The current client is already the owner (no need to request ownership).
        /// <see cref="RequestRequiredNotSet"/>: The <see cref="OwnershipStatus.RequestRequired"/> flag is not set on this <see cref="NetworkObject"/>
        /// <see cref="Locked"/>: The current owner has locked ownership which means requests are not available at this time.
        /// <see cref="RequestInProgress"/>: There is already a known request in progress. You can scan for ownership changes and try upon
        /// <see cref="SessionOwnerOnly"/>: This object is marked as SessionOwnerOnly and therefore cannot be requested
        /// a change in ownership or just try again after a specific period of time or no longer attempt to request ownership.
        /// </summary>
        public enum OwnershipRequestStatus
        {
            /// <summary>
            /// The request for ownership was sent (does not mean it will be granted, but the request was sent)
            /// </summary>
            RequestSent,

            /// <summary>
            /// The current client is already the owner (no need to request ownership)
            /// </summary>
            AlreadyOwner,

            /// <summary>
            /// The OwnershipStatus.RequestRequired flag is not set on this NetworkObject
            /// </summary>
            RequestRequiredNotSet,

            /// <summary>
            /// The current owner has locked ownership which means requests are not available at this time
            /// </summary>
            Locked,

            /// <summary>
            /// There is already a known request in progress. You can scan for ownership changes and try again
            /// after a specific period of time or no longer attempt to request ownership
            /// </summary>
            RequestInProgress,

            /// <summary>
            /// This object is marked as SessionOwnerOnly and therefore cannot be requested
            /// </summary>
            SessionOwnerOnly,

            /// <summary>
            /// It is invalid to request ownership at this time
            /// </summary>
            InvalidOperation,
        }

        /// <summary>
        /// Invoke this from a non-authority client to request ownership.
        /// </summary>
        /// <remarks>
        /// The <see cref="OwnershipRequestStatus"/> results of requesting ownership:
        /// <see cref="OwnershipRequestStatus.RequestSent"/>: The request for ownership was sent (does not mean it will be granted, but the request was sent).
        /// <see cref="OwnershipRequestStatus.AlreadyOwner"/>: The current client is already the owner (no need to request ownership).
        /// <see cref="OwnershipRequestStatus.RequestRequiredNotSet"/>: The <see cref="OwnershipStatus.RequestRequired"/> flag is not set on this <see cref="NetworkObject"/>
        /// <see cref="OwnershipRequestStatus.Locked"/>: The current owner has locked ownership which means requests are not available at this time.
        /// <see cref="OwnershipRequestStatus.RequestInProgress"/>: There is already a known request in progress. You can scan for ownership changes and try upon.
        /// <see cref="OwnershipRequestStatus.SessionOwnerOnly"/>: This object can only belong the the session owner and so cannot be requested.
        /// <see cref="OwnershipRequestStatus.InvalidOperation"/>: It is invalid to request ownership of this object at this time.
        /// a change in ownership or just try again after a specific period of time or no longer attempt to request ownership.
        /// </remarks>
        /// <returns><see cref="OwnershipRequestStatus"/></returns>
        public OwnershipRequestStatus RequestOwnership()
        {
            // An ownership change request can only be made if spawned.
            if (!IsSpawned)
            {
                if (NetworkManagerOwner.LogLevel <= LogLevel.Normal)
                {
                    NetworkLog.LogErrorServer($"[{name}][Invalid Operation] Cannot request ownership of an NetworkObject before it is spawned.");
                }

                return OwnershipRequestStatus.InvalidOperation;
            }
            // Exit early the local client is already the owner
            if (OwnerClientId == NetworkManagerOwner.LocalClientId)
            {
                return OwnershipRequestStatus.AlreadyOwner;
            }

            // Exit early if it doesn't have the RequestRequired flag
            if (!IsOwnershipRequestRequired)
            {
                return OwnershipRequestStatus.RequestRequiredNotSet;
            }

            // Exit early if it is locked
            if (IsOwnershipLocked)
            {
                return OwnershipRequestStatus.Locked;
            }

            // Exit early if there is already a request in progress
            if (IsRequestInProgress)
            {
                return OwnershipRequestStatus.RequestInProgress;
            }

            // Exit early if it has the SessionOwner flag
            if (IsOwnershipSessionOwner)
            {
                return OwnershipRequestStatus.SessionOwnerOnly;
            }

            // Otherwise, send the request ownership message
            var changeOwnership = new ChangeOwnershipMessage
            {
                ChangeMessageType = ChangeOwnershipMessage.ChangeType.RequestOwnership,
                NetworkObjectId = NetworkObjectId,
                OwnerClientId = OwnerClientId,
                ClientIdCount = 1,
                RequestClientId = NetworkManagerOwner.LocalClientId,
                ClientIds = new ulong[1] { OwnerClientId },
                DistributedAuthorityMode = true,
                OwnershipFlags = (ushort)Ownership,
            };

            var sendTarget = NetworkManagerOwner.DAHost ? OwnerClientId : NetworkManager.ServerClientId;
            NetworkManagerOwner.ConnectionManager.SendMessage(ref changeOwnership, MessageDeliveryType<ChangeOwnershipMessage>.DefaultDelivery, sendTarget);

            return OwnershipRequestStatus.RequestSent;
        }

        /// <summary>
        /// The delegate handler declaration used by <see cref="OnOwnershipRequested"/>.
        /// </summary>
        /// <param name="clientRequesting">The ClientId of the client requesting ownership</param>
        /// <returns>True to approve the ownership request, false to deny the request and prevent ownership transfer</returns>
        public delegate bool OnOwnershipRequestedDelegateHandler(ulong clientRequesting);

        /// <summary>
        /// The <see cref="OnOwnershipRequestedDelegateHandler"/> callback that can be used
        /// to control when ownership can be transferred to a non-authority client.
        /// </summary>
        /// <remarks>
        /// Requesting ownership requires the <see cref="Ownership"/> flags to have the <see cref="OwnershipStatus.RequestRequired"/> flag set.
        /// </remarks>
        public OnOwnershipRequestedDelegateHandler OnOwnershipRequested;

        /// <summary>
        /// Invoked by ChangeOwnershipMessage
        /// </summary>
        /// <param name="clientRequestingOwnership">the client requesting ownership</param>
        internal void OwnershipRequest(ulong clientRequestingOwnership)
        {
            var response = OwnershipRequestResponseStatus.Approved;

            // Do a last check to make sure this NetworkObject can be requested
            // CMB-DANGO-TODO: We could help optimize this process and check the below flags on the service side.
            // It wouldn't cover the scenario were an update was in-bound to the service from the owner, but it would
            // handle the case where something had already changed and the service was already "aware" of the change.
            if (IsOwnershipLocked)
            {
                response = OwnershipRequestResponseStatus.Locked;
            }
            else if (IsRequestInProgress)
            {
                response = OwnershipRequestResponseStatus.RequestInProgress;
            }
            else if (!(IsOwnershipRequestRequired || IsOwnershipTransferable) || IsOwnershipSessionOwner)
            {
                response = OwnershipRequestResponseStatus.CannotRequest;
            }

            // Finally, check to see if OnOwnershipRequested is registered and if user script is allowing
            // this transfer of ownership
            try
            {
                if (OnOwnershipRequested != null && !OnOwnershipRequested.Invoke(clientRequestingOwnership))
                {
                    response = OwnershipRequestResponseStatus.Denied;
                }
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                response = OwnershipRequestResponseStatus.Denied;
            }

            // If we made it here and the response is still approved, then change ownership
            if (response == OwnershipRequestResponseStatus.Approved)
            {
                // When requested and approved, the owner immediately sets the Requested flag **prior to**
                // changing the ownership. This prevents race conditions from happening.
                // Until the ownership change has propagated out, requests can still flow through this owner,
                // but by that time this owner's instance will have the extended Requested flag and will
                // respond to any additional ownership request with OwnershipRequestResponseStatus.RequestInProgress.
                AddOwnershipExtended(OwnershipStatusExtended.Requested);

                // This action is always authorized as long as the client still has authority.
                // We need to pass in that this is a request approval ownership change.
                NetworkManagerOwner.SpawnManager.ChangeOwnership(this, clientRequestingOwnership, m_HasAuthority, true);
            }
            else
            {
                // Otherwise, send back the reason why the ownership request was denied for the clientRequestingOwnership
                // Notes:
                // We always apply the <see cref="NetworkManager.LocalClientId"/> as opposed to <see cref="OwnerClientId"/> to the
                // <see cref="ChangeOwnershipMessage.OwnerClientId"/> value as ownership could have changed and the denied requests
                // targeting this instance are because there is a request pending.
                // DANGO-TODO: What happens if the client requesting disconnects prior to responding with the update in request pending?
                var changeOwnership = new ChangeOwnershipMessage
                {
                    ChangeMessageType = ChangeOwnershipMessage.ChangeType.RequestDenied,
                    NetworkObjectId = NetworkObjectId,
                    OwnerClientId = NetworkManagerOwner.LocalClientId, // Always use the local clientId (see above notes)
                    RequestClientId = clientRequestingOwnership,
                    DistributedAuthorityMode = true,
                    OwnershipRequestResponseStatus = (byte)response,
                    OwnershipFlags = (ushort)Ownership,
                };

                var sendTarget = NetworkManagerOwner.DAHost ? clientRequestingOwnership : NetworkManager.ServerClientId;
                NetworkManagerOwner.ConnectionManager.SendMessage(ref changeOwnership, MessageDeliveryType<ChangeOwnershipMessage>.DefaultDelivery, sendTarget);
            }
        }

        /// <summary>
        /// What is returned via <see cref="OnOwnershipRequestResponse"/> after an ownership request has been sent via <see cref="RequestOwnership"/>
        /// </summary>
        public enum OwnershipRequestResponseStatus
        {
            /// <summary>
            /// The ownership request was approved and the requesting client has gained ownership on the local instance
            /// </summary>
            Approved,

            /// <summary>
            /// The ownership request was denied because the object became locked after the request was sent
            /// </summary>
            Locked,

            /// <summary>
            /// The ownership request was denied because another request was already in progress when this request was received
            /// </summary>
            RequestInProgress,

            /// <summary>
            /// The ownership request was denied because the RequestRequired status changed while the request was in flight
            /// </summary>
            CannotRequest,

            /// <summary>
            /// The ownership request was denied by the authority instance (<see cref="OnOwnershipRequested"/> returned false)
            /// </summary>
            Denied,
        }

        /// <summary>
        /// The delegate handler declaration used by <see cref="OnOwnershipRequestResponse"/>.
        /// </summary>
        /// <param name="ownershipRequestResponse">The status indicating whether the ownership request was approved or the reason for denial</param>
        public delegate void OnOwnershipRequestResponseDelegateHandler(OwnershipRequestResponseStatus ownershipRequestResponse);

        /// <summary>
        /// The <see cref="OnOwnershipRequestedDelegateHandler"/> callback that can be used
        /// to control when ownership can be transferred to a non-authority client.
        /// </summary>
        /// <remarks>
        /// Requesting ownership requires the <see cref="Ownership"/> flags to have the <see cref="OwnershipStatus.RequestRequired"/> flag set.
        /// </remarks>
        public OnOwnershipRequestResponseDelegateHandler OnOwnershipRequestResponse;

        /// <summary>
        /// Invoked when a request is denied
        /// </summary>
        internal void OwnershipRequestResponse(OwnershipRequestResponseStatus ownershipRequestResponse)
        {
            try
            {
                OnOwnershipRequestResponse?.Invoke(ownershipRequestResponse);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        /// <summary>
        /// When passed as a parameter in <see cref="SetOwnershipStatus"/>, the following additional locking actions will occur:
        /// - <see cref="None"/>: (default) No locking action
        /// - <see cref="SetAndLock"/>: Will set the passed in flags and then lock the <see cref="NetworkObject"/>
        /// - <see cref="SetAndUnlock"/>: Will set the passed in flags and then unlock the <see cref="NetworkObject"/>
        /// </summary>
        public enum OwnershipLockActions
        {
            /// <summary>
            /// No additional locking action will be performed
            /// </summary>
            None,

            /// <summary>
            /// Sets the specified ownership flags and then locks the NetworkObject
            /// </summary>
            SetAndLock,

            /// <summary>
            /// Sets the specified ownership flags and then unlocks the NetworkObject
            /// </summary>
            SetAndUnlock
        }

        /// <summary>
        /// Adds an <see cref="OwnershipStatus"/> flag to the <see cref="Ownership"/> flags
        /// </summary>
        /// <param name="status">flag(s) to update</param>
        /// <param name="clearAndSet">defaults to false, but when true will clear the permissions and then set the permissions flags</param>
        /// <param name="lockAction">defaults to <see cref="OwnershipLockActions.None"/>, but when set it to anther action type it will either lock or unlock ownership after setting the flags</param>
        /// <returns>true (applied)/false (not applied)</returns>
        /// <remarks>
        /// If it returns false, then this means the flag(s) you are attempting to
        /// set were already set on the <see cref="NetworkObject"/> instance.
        /// If it returns true, then the flags were set and an ownership update message
        /// was sent to all observers of the <see cref="NetworkObject"/> instance.
        /// </remarks>
        public bool SetOwnershipStatus(OwnershipStatus status, bool clearAndSet = false, OwnershipLockActions lockAction = OwnershipLockActions.None)
        {
            if (status.HasFlag(OwnershipStatus.SessionOwner) && !NetworkManagerOwner.LocalClient.IsSessionOwner)
            {
                NetworkLog.LogWarning($"[{name}] Only the session owner is allowed to set the ownership status to session owner only.");
                return false;
            }

            // If it already has the flag do nothing
            if (!clearAndSet && Ownership.HasFlag(status))
            {
                return false;
            }

            if (clearAndSet || status == OwnershipStatus.None)
            {
                Ownership = OwnershipStatus.None;
            }

            if (status.HasFlag(OwnershipStatus.SessionOwner))
            {
                Ownership = OwnershipStatus.SessionOwner;
            }
            else if (Ownership.HasFlag(OwnershipStatus.SessionOwner))
            {
                NetworkLog.LogWarning($"[{name}] No other ownership statuses may be set while SessionOwner is set.");
                return false;
            }
            else
            {
                // Faster to just OR a None status than to check
                // if it is !None before "OR'ing".
                Ownership |= status;

                if (lockAction != OwnershipLockActions.None)
                {
                    SetOwnershipLock(lockAction == OwnershipLockActions.SetAndLock);
                }
            }

            SendOwnershipStatusUpdate();

            return true;
        }

        /// <summary>
        /// Use this method to remove one or more ownership flags from the NetworkObject.
        /// If you want to clear and then set, use <see cref="SetOwnershipStatus"/>.
        /// </summary>
        /// <param name="status">the flag(s) to remove</param>
        /// <returns>true/false</returns>
        /// <remarks>
        /// If it returns false, then this means the flag(s) you are attempting to
        /// remove were not already set on the <see cref="NetworkObject"/> instance.
        /// If it returns true, then the flags were removed and an ownership update message
        /// was sent to all observers of the <see cref="NetworkObject"/> instance.
        /// </remarks>
        public bool RemoveOwnershipStatus(OwnershipStatus status)
        {
            // If it doesn't have the ownership flag or we are trying to remove the None permission, then return false
            if (!Ownership.HasFlag(status) || status == OwnershipStatus.None)
            {
                return false;
            }

            Ownership &= ~status;

            SendOwnershipStatusUpdate();

            return true;
        }

        /// <summary>
        /// Sends an update ownership status to all non-owner clients
        /// </summary>
        internal void SendOwnershipStatusUpdate()
        {
            // If there are no remote observers, then exit early
            if (!HasRemoteObservers)
            {
                return;
            }

            var changeOwnership = new ChangeOwnershipMessage
            {
                ChangeMessageType = ChangeOwnershipMessage.ChangeType.OwnershipFlagsUpdate,
                NetworkObjectId = NetworkObjectId,
                OwnerClientId = OwnerClientId,
                DistributedAuthorityMode = true,
                OwnershipFlags = (ushort)Ownership,
            };

            if (NetworkManagerOwner.DAHost)
            {
                foreach (var clientId in Observers)
                {
                    if (clientId == NetworkManagerOwner.LocalClientId)
                    {
                        continue;
                    }
                    NetworkManagerOwner.ConnectionManager.SendMessage(ref changeOwnership, MessageDeliveryType<ChangeOwnershipMessage>.DefaultDelivery, clientId);
                }
            }
            else
            {
                changeOwnership.ClientIdCount = Observers.Count;
                changeOwnership.ClientIds = Observers.ToArray();
                NetworkManagerOwner.ConnectionManager.SendMessage(ref changeOwnership, MessageDeliveryType<ChangeOwnershipMessage>.DefaultDelivery, NetworkManager.ServerClientId);
            }
        }

        /// <summary>
        /// Use this method to determine if a <see cref="NetworkObject"/> has one or more ownership flags set.
        /// </summary>
        /// <param name="status">one or more <see cref="OwnershipStatus"/> flags</param>
        /// <returns>true if the flag(s) are set and false if the flag or any one of the flags are not set</returns>
        public bool HasOwnershipStatus(OwnershipStatus status)
        {
            return Ownership.HasFlag(status);
        }

        /// <summary>
        /// This property can be used in client-server or distributed authority modes to determine if the local instance has authority.
        /// When in client-server mode, the server will always have authority over the NetworkObject and associated NetworkBehaviours.
        /// When in distributed authority mode, the owner is always the authority.
        /// </summary>
        /// <remarks>
        /// When in client-server mode, authority should is not considered the same as ownership.
        /// </remarks>
        public bool HasAuthority => IsSpawned ? m_HasAuthority : !NetworkManager.DistributedAuthorityMode && NetworkManager.IsServer;

        private bool m_HasAuthority;

        /// <summary>
        /// The NetworkManager that owns this NetworkObject.
        /// This property controls where this NetworkObject belongs.
        /// This property will be null when the NetworkObject is not spawned.
        /// In the future this is the path where alternative NetworkManagers should be injected for running multi NetworkManagers
        /// </summary>
        internal NetworkManager NetworkManagerOwner;

        /// <summary>
        /// Gets the unique Id of this object that is synced across the network
        /// </summary>
        public ulong NetworkObjectId { get; internal set; }

        /// <summary>
        /// Gets the ClientId of the owner of this NetworkObject
        /// </summary>
        public ulong OwnerClientId { get; internal set; }

        internal ulong PreviousOwnerId;

        /// <summary>
        /// If true, the object will always be replicated as root on clients and the parent will be ignored.
        /// </summary>
        [Tooltip("If enabled (default disabled), instances of this NetworkObject will ignore any parent(s) it might have and replicate on clients as the root being its parent.")]
        public bool AlwaysReplicateAsRoot;

        /// <summary>
        /// Gets if this object is a player object
        /// </summary>
        public bool IsPlayerObject { get; internal set; }

        /// <summary>
        /// Determines if the associated NetworkObject's transform will get
        /// synchronized when spawned.
        /// </summary>
        /// <remarks>
        /// For things like in-scene placed NetworkObjects that have no visual
        /// components can help reduce the instance's initial synchronization
        /// bandwidth cost. This can also be useful for UI elements that have
        /// a predetermined fixed position.
        /// </remarks>
        [Tooltip("If enabled (default enabled), newly joining clients will be synchronized with the transform of the associated GameObject this component is attached to. Typical use case" +
            " scenario would be for management objects or in-scene placed objects that don't move and already have their transform settings applied within the scene information.")]
        public bool SynchronizeTransform = true;

        /// <summary>
        /// Gets if the object is the personal clients player object
        /// </summary>
        public bool IsLocalPlayer => IsSpawned && IsPlayerObject && OwnerClientId == NetworkManagerOwner.LocalClientId;

        /// <summary>
        /// Gets if the object is owned by the local player or if the object is the local player object
        /// </summary>
        public bool IsOwner => IsSpawned && OwnerClientId == NetworkManagerOwner.LocalClientId;

        /// <summary>
        /// Gets whether or not the object is owned by anyone
        /// </summary>
        public bool IsOwnedByServer => IsSpawned && OwnerClientId == NetworkManager.ServerClientId;

        /// <summary>
        /// Gets if the object has yet been spawned across the network
        /// </summary>
        public bool IsSpawned { get; internal set; }

        /// <summary>
        /// Gets if the object is a SceneObject.
        /// </summary>
        /// <remarks>
        /// This method is marked for deprecation.<br />
        /// Use <see cref="InScenePlaced"/> instead.
        /// </remarks>
        [Obsolete("Use InScenePlaced instead", true)]
        public bool? IsSceneObject { get; internal set; }

        /// <summary>
        /// The serialized value.
        /// </summary>
        [field: HideInInspector]
        [field: SerializeField]
        private bool m_InScenePlaced;

        /// <summary>
        /// True if this object is placed in a scene; false otherwise.
        /// </summary>
        public bool InScenePlaced
        {
            get
            {
                return m_InScenePlaced;
            }
            internal set
            {
                m_InScenePlaced = value;
            }
        }

        /// <summary>
        /// This provides a means to determine if the post processing had applied
        /// the in-scene placed status or if it was already serialized. This is used
        /// when determining if the thing being spawned is a valid thing to spawn.
        /// </summary>
        internal bool InScenePlacedPostProcessorMarkedDuringRuntime;

        /// <summary>
        /// Sets whether this NetworkObject was instantiated as part of a scene
        /// </summary>
        /// <remarks>Only use this when using custom scene loading</remarks>
        /// <param name="isSceneObject">When true, marks this as a scene-instantiated object; when false, marks it as runtime-instantiated</param>
        [Obsolete("SetSceneObjectStatus is now calculated during the build.", true)]
        public void SetSceneObjectStatus(bool isSceneObject = false)
        {
        }

        /// <summary>
        /// Gets whether or not the object should be automatically removed when the scene is unloaded.
        /// </summary>
        public bool DestroyWithScene { get; set; }
        internal bool DestroyPendingSceneEvent;

        /// <summary>
        /// When set to true and the active scene is changed, this will automatically migrate the <see cref="NetworkObject"/>
        /// into the new active scene on both the server and client instances.
        /// </summary>
        /// <remarks>
        /// - This only applies to dynamically spawned <see cref="NetworkObject"/>s.
        /// - This only works when using integrated scene management (<see cref="NetworkSceneManager"/>).
        ///
        /// If there are more than one scenes loaded and the currently active scene is unloaded, then typically
        /// the <see cref="SceneManager"/> will automatically assign a new active scene. Similar to <see cref="DestroyWithScene"/>
        /// being set to <see cref="false"/>, this prevents any <see cref="NetworkObject"/> from being destroyed
        /// with the unloaded active scene by migrating it into the automatically assigned active scene.
        /// Additionally, this is can be useful in some seamless scene streaming implementations.
        /// Note:
        /// Only having <see cref="ActiveSceneSynchronization"/> set to true will *not* synchronize clients when
        /// changing a <see cref="NetworkObject"/>'s scene via <see cref="SceneManager.MoveGameObjectToScene(GameObject, Scene)"/>.
        /// To synchronize clients of a <see cref="NetworkObject"/>'s scene being changed via <see cref="SceneManager.MoveGameObjectToScene(GameObject, Scene)"/>,
        /// make sure <see cref="SceneMigrationSynchronization"/> is enabled (it is by default).
        /// </remarks>
        [Tooltip("When enabled (default disabled), spawned instances of this NetworkObject will automatically migrate to any newly assigned active scene.")]
        public bool ActiveSceneSynchronization;

        /// <summary>
        /// When enabled (the default), if a <see cref="NetworkObject"/> is migrated to a different scene (active or not)
        /// via <see cref="SceneManager.MoveGameObjectToScene(GameObject, Scene)"/> on the server side all client
        /// instances will be synchronized  and the <see cref="NetworkObject"/> migrated into the newly assigned scene.
        /// The updated scene migration will get synchronized with late joining clients as well.
        /// </summary>
        /// <remarks>
        /// - This only applies to dynamically spawned <see cref="NetworkObject"/>s.
        /// - This only works when using integrated scene management (<see cref="NetworkSceneManager"/>).
        /// Note:
        /// You can have both <see cref="ActiveSceneSynchronization"/> and <see cref="SceneMigrationSynchronization"/> enabled.
        /// The primary difference between the two is that <see cref="SceneMigrationSynchronization"/> only synchronizes clients
        /// when the server migrates a <see cref="NetworkObject"/> to a new scene. If the scene is unloaded and <see cref="DestroyWithScene"/>
        /// is <see cref="true"/> and <see cref="ActiveSceneSynchronization"/> is <see cref="false"/> and the scene is not the currently
        /// active scene, then the <see cref="NetworkObject"/> will be destroyed.
        /// </remarks>
        [Tooltip("When enabled (default enabled), dynamically spawned instances of this NetworkObject's migration to a different scene will automatically be synchronized amongst clients.")]
        public bool SceneMigrationSynchronization = true;

        /// <summary>
        /// Notifies when the NetworkObject is migrated into a new scene
        /// </summary>
        /// <remarks>
        /// - <see cref="ActiveSceneSynchronization"/> or <see cref="SceneMigrationSynchronization"/> (or both) need to be enabled
        /// - This only applies to dynamically spawned <see cref="NetworkObject"/>s.
        /// - This only works when using integrated scene management (<see cref="NetworkSceneManager"/>).
        /// </remarks>
        public Action OnMigratedToNewScene;

        /// <summary>
        /// When set to false, the NetworkObject will be spawned with no observers initially (other than the server)
        /// </summary>
        [Tooltip("When disabled (default enabled), the NetworkObject will spawn with no observers. You control object visibility using NetworkShow. This applies to newly joining clients as well.")]
        public bool SpawnWithObservers = true;

        /// <summary>
        /// Delegate type for checking visibility
        /// </summary>
        /// <param name="clientId">The clientId to check visibility for</param>
        /// <returns>True if the object should be visible to the specified client, false otherwise</returns>
        public delegate bool VisibilityDelegate(ulong clientId);

        /// <summary>
        /// Delegate invoked when the netcode needs to know if the object should be visible to a client, if null it will assume true
        /// </summary>
        public VisibilityDelegate CheckObjectVisibility = null;

        /// <summary>
        /// Returns true if the object should be visible to the specified client, false otherwise
        /// Defaults to the object being visible.
        /// </summary>
        internal bool InvokeCheckObjectVisibility(ulong clientId)
        {
            if (CheckObjectVisibility == null)
            {
                return true;
            }
            try
            {
                return CheckObjectVisibility(clientId);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                return true;
            }
        }

        /// <summary>
        /// Delegate type for checking spawn options
        /// </summary>
        /// <param name="clientId">The clientId to check spawn options for</param>
        /// <returns>True if the object should be spawned for the specified client, false otherwise</returns>
        public delegate bool SpawnDelegate(ulong clientId);

        /// <summary>
        /// Delegate invoked when the netcode needs to know if it should include the transform when spawning the object, if null it will assume true
        /// </summary>
        public SpawnDelegate IncludeTransformWhenSpawning = null;

        /// <summary>
        /// Whether or not to destroy this object if it's owner is destroyed.
        /// If true, the objects ownership will be given to the server.
        /// </summary>
        [Tooltip("When enabled (default disabled), instances of this NetworkObject will not be destroyed if the owning client disconnects.")]
        public bool DontDestroyWithOwner;

        /// <summary>
        /// Whether or not to enable automatic NetworkObject parent synchronization.
        /// </summary>
        [Tooltip("When disabled (default enabled), NetworkObject parenting will not be automatically synchronized. This is typically used when you want to implement your own custom parenting solution.")]
        public bool AutoObjectParentSync = true;

        /// <summary>
        /// Determines if the owner will apply transform values sent by the parenting message.
        /// </summary>
        /// <remarks>
        /// When enabled, the resultant parenting transform changes sent by the authority will be applied on all instances. <br />
        /// When disabled, the resultant parenting transform changes sent by the authority will not be applied on the owner's instance. <br />
        /// When disabled, all non-owner instances will still be synchronized by the authority's transform values when parented.
        /// When using a <see cref="NetworkTopologyTypes.ClientServer"/> network topology and an owner authoritative motion model, disabling this can help smooth parenting transitions.
        /// When using a <see cref="NetworkTopologyTypes.DistributedAuthority"/> network topology this will have no impact on the owner's instance since only the authority/owner can parent.
        /// </remarks>
        [Tooltip("When disabled (default enabled), the owner will not apply a server or host's transform properties when parenting changes. Primarily useful for client-server network topology configurations.")]
        public bool SyncOwnerTransformWhenParented = true;

        /// <summary>
        /// Client-Server specific, when enabled an owner of a NetworkObject can parent locally as opposed to requiring the owner to notify the server it would like to be parented.
        /// This behavior is always true when using a distributed authority network topology and does not require it to be set.
        /// </summary>
        [Tooltip("When enabled (default disabled), owners can parent a NetworkObject locally without having to send an RPC to the server or host. Only pertinent when using client-server network topology configurations.")]
        public bool AllowOwnerToParent;

        internal readonly HashSet<ulong> Observers = new HashSet<ulong>();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void AddObserver(ulong clientId)
        {
#if NETCODE_DEBUG_OBSERVERS
            Debug.Log($"[{nameof(NetworkObject)}][{name}-{NetworkObjectId}] Adding Client-{clientId} as an observer.");
#endif
            Observers.Add(clientId);
        }

#if MULTIPLAYER_TOOLS
        private string m_CachedNameForMetrics;
#endif
        internal string GetNameForMetrics()
        {
#if MULTIPLAYER_TOOLS
            return m_CachedNameForMetrics ??= name;
#else
            return null;
#endif
        }

        private readonly HashSet<ulong> m_EmptyULongHashSet = new HashSet<ulong>();
        /// <summary>
        /// Returns Observers enumerator
        /// </summary>
        /// <returns>Observers enumerator</returns>
        public HashSet<ulong>.Enumerator GetObservers()
        {
            if (!IsSpawned)
            {
                return m_EmptyULongHashSet.GetEnumerator();
            }

            return Observers.GetEnumerator();
        }

        /// <summary>
        /// Whether or not this object is visible to a specific client
        /// </summary>
        /// <param name="clientId">The clientId of the client</param>
        /// <returns>True if the client knows about the object</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsNetworkVisibleTo(ulong clientId)
        {
            if (!IsSpawned)
            {
                return false;
            }
            return Observers.Contains(clientId);
        }

        /// <summary>
        ///  In the event the scene of origin gets unloaded, we keep
        ///  the most important part to uniquely identify in-scene
        ///  placed NetworkObjects
        /// </summary>
        internal NetworkSceneHandle SceneOriginHandle;

        /// <summary>
        /// The server-side scene origin handle
        /// </summary>
        internal NetworkSceneHandle NetworkSceneHandle;

        private Scene m_SceneOrigin;
        /// <summary>
        /// The scene where the NetworkObject was first instantiated
        /// Note: Primarily for in-scene placed NetworkObjects
        /// We need to keep track of the original scene of origin for
        /// the NetworkObject in order to be able to uniquely identify it
        /// using the scene of origin's handle.
        /// </summary>
        internal Scene SceneOrigin
        {
            get => m_SceneOrigin;

            set
            {
                if (SceneOriginHandle.IsEmpty() && value.IsValid() && value.isLoaded)
                {
                    SceneOriginHandle = value.handle;
                }

                // The scene origin should only be set once.
                // Once set, it should never change.
                if (!m_SceneOrigin.IsValid())
                {
                    m_SceneOrigin = value;
                }
            }
        }

        /// <summary>
        /// Helper method to return the correct scene handle
        /// Note: Do not use this within NetworkSpawnManager.SpawnNetworkObjectLocallyCommon
        /// </summary>
        internal NetworkSceneHandle GetSceneOriginHandle()
        {
            NetworkLog.InternalAssert(!(IsSpawned && InScenePlaced && SceneOriginHandle.IsEmpty()), $"Spawned in scene placed NetworkObject {name} should always have a valid SceneOriginHandle");

            return !SceneOriginHandle.IsEmpty() ? SceneOriginHandle : gameObject.scene.handle;
        }

        /// <summary>
        /// Makes the previously hidden <see cref="NetworkObject"/> "netcode visible" to the targeted client.
        /// </summary>
        /// <remarks>
        /// Usage: Use to start sending updates for a previously hidden <see cref="NetworkObject"/> to the targeted client.<br />
        /// <br />
        /// Dynamically Spawned: <see cref="NetworkObject"/>s will be instantiated and spawned on the targeted client side.<br />
        /// In-Scene Placed: The instantiated but despawned <see cref="NetworkObject"/>s will be spawned on the targeted client side.<br />
        /// <br />
        /// See Also:<br />
        /// <see cref="NetworkShow(ulong)"/><br />
        /// <see cref="NetworkHide(ulong)"/> or <see cref="NetworkHide(List{NetworkObject}, ulong)"/><br />
        /// </remarks>
        /// <param name="clientId">The targeted client</param>
        public void NetworkShow(ulong clientId)
        {
            if (!IsSpawned)
            {
                if (NetworkManagerOwner.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogErrorServer($"[{name}] Attempted NetworkShow while {nameof(NetworkObject)} not spawned.");
                }
                return;
            }

            if (!m_HasAuthority)
            {
                if (NetworkManagerOwner.DistributedAuthorityMode)
                {
                    if (NetworkManagerOwner.LogLevel <= LogLevel.Error)
                    {
                        NetworkLog.LogError($"[{name}] Only the owner-authority can change visibility when distributed authority mode is enabled!");
                    }
                    return;
                }
                else
                {
                    if (NetworkManagerOwner.LogLevel <= LogLevel.Error)
                    {
                        NetworkLog.LogError($"[{name}] Only the server can change visibility!");
                    }
                    return;
                }
            }

            if (Observers.Contains(clientId))
            {
                if (NetworkManagerOwner.LogLevel <= LogLevel.Developer)
                {
                    NetworkLog.LogWarning($"[{name}] {nameof(NetworkObject)} is already visible to Client-{clientId}! (ignoring)");
                }
                return;
            }

            if (!InvokeCheckObjectVisibility(clientId))
            {
                if (NetworkManagerOwner.LogLevel <= LogLevel.Normal)
                {
                    NetworkLog.LogWarning($"[NetworkShow] Trying to make {nameof(NetworkObject)} {name} visible to client ({clientId}) but {nameof(CheckObjectVisibility)} returned false!");
                }
                return;
            }
            NetworkManagerOwner.SpawnManager.MarkObjectForShowingTo(this, clientId);
            AddObserver(clientId);
        }


        /// <summary>
        /// Makes a list of previously hidden <see cref="NetworkObject"/>s "netcode visible" for the client specified.
        /// </summary>
        /// <remarks>
        /// Usage: Use to start sending updates for previously hidden <see cref="NetworkObject"/>s to the targeted client.<br />
        /// <br />
        /// Dynamically Spawned: <see cref="NetworkObject"/>s will be instantiated and spawned on the targeted client's side.<br />
        /// In-Scene Placed: Already instantiated but despawned <see cref="NetworkObject"/>s will be spawned on the targeted client's side.<br />
        /// <br />
        /// See Also:<br />
        /// <see cref="NetworkShow(ulong)"/><br />
        /// <see cref="NetworkHide(ulong)"/> or <see cref="NetworkHide(List{NetworkObject}, ulong)"/><br />
        /// </remarks>
        /// <param name="networkObjects">The objects to become "netcode visible" to the targeted client</param>
        /// <param name="clientId">The targeted client</param>
        public static void NetworkShow(List<NetworkObject> networkObjects, ulong clientId)
        {
            if (networkObjects == null || networkObjects.Count == 0)
            {
                NetworkLog.LogErrorServer($"At least one {nameof(NetworkObject)} has to be provided when showing a list of {nameof(NetworkObject)}s!");
                return;
            }
            foreach (var networkObject in networkObjects)
            {
                networkObject.NetworkShow(clientId);
            }
        }

        /// <summary>
        /// Hides the <see cref="NetworkObject"/> from the targeted client.
        /// </summary>
        /// <remarks>
        /// Usage: Use to stop sending updates to the targeted client, "netcode invisible", for a currently visible <see cref="NetworkObject"/>.<br />
        /// <br />
        /// Dynamically Spawned: <see cref="NetworkObject"/>s will be de-spawned and destroyed on the targeted client's side.<br />
        /// In-Scene Placed: <see cref="NetworkObject"/>s will only be de-spawned on the targeted client's side.<br />
        /// <br />
        /// See Also:<br />
        /// <see cref="NetworkHide(List{NetworkObject}, ulong)"/><br />
        /// <see cref="NetworkShow(ulong)"/> or <see cref="NetworkShow(List{NetworkObject}, ulong)"/><br />
        /// </remarks>
        /// <param name="clientId">The targeted client</param>
        public void NetworkHide(ulong clientId)
        {
            if (!IsSpawned)
            {
                if (NetworkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogErrorServer($"[{name}] Attempted NetworkHide while {nameof(NetworkObject)} is not spawned.");
                }
                return;
            }

            if (!m_HasAuthority)
            {
                if (NetworkManagerOwner.DistributedAuthorityMode)
                {
                    if (NetworkManagerOwner.LogLevel <= LogLevel.Error)
                    {
                        NetworkLog.LogError($"[{name}] Only the owner-authority can change visibility when distributed authority mode is enabled!");
                    }
                    return;
                }
                else
                {
                    if (NetworkManagerOwner.LogLevel <= LogLevel.Error)
                    {
                        NetworkLog.LogError($"[{name}] Only the server can change visibility!");
                    }
                    return;
                }
            }

            if (!NetworkManagerOwner.SpawnManager.RemoveObjectFromShowingTo(this, clientId))
            {
                if (!Observers.Contains(clientId))
                {
                    if (NetworkManagerOwner.LogLevel <= LogLevel.Developer)
                    {
                        NetworkLog.LogWarning($"[{name}] {nameof(NetworkObject)} already hidden from Client-{clientId}! (ignoring)");
                    }
                    return;
                }
                Observers.Remove(clientId);

                var message = new DestroyObjectMessage
                {
                    NetworkObjectId = NetworkObjectId,
                    DestroyGameObject = !InScenePlaced,
                    IsDistributedAuthority = NetworkManagerOwner.DistributedAuthorityMode,
                    IsTargetedDestroy = NetworkManagerOwner.DistributedAuthorityMode,
                    TargetClientId = clientId, // Just always populate this value whether we write it or not
                    DeferredDespawnTick = DeferredDespawnTick,
                };

                var size = 0;
                if (NetworkManagerOwner.DistributedAuthorityMode)
                {
                    if (!NetworkManagerOwner.DAHost)
                    {
                        // Send destroy call to service or DAHost
                        size = NetworkManagerOwner.ConnectionManager.SendMessage(ref message, MessageDeliveryType<DestroyObjectMessage>.DefaultDelivery, NetworkManager.ServerClientId);
                    }
                    else // DAHost mocking service
                    {
                        // Send destroy call
                        size = NetworkManagerOwner.ConnectionManager.SendMessage(ref message, MessageDeliveryType<DestroyObjectMessage>.DefaultDelivery, clientId);
                        // Broadcast the destroy to all clients so they can update their observers list
                        foreach (var client in NetworkManagerOwner.ConnectionManager.ConnectedClientIds)
                        {
                            if (client == clientId || client == NetworkManagerOwner.LocalClientId)
                            {
                                continue;
                            }
                            size += NetworkManagerOwner.ConnectionManager.SendMessage(ref message, MessageDeliveryType<DestroyObjectMessage>.DefaultDelivery, client);
                        }
                    }
                }
                else
                {
                    // Send destroy call
                    size = NetworkManagerOwner.ConnectionManager.SendMessage(ref message, MessageDeliveryType<DestroyObjectMessage>.DefaultDelivery, clientId);
                }
                NetworkManagerOwner.NetworkMetrics.TrackObjectDestroySent(clientId, this, size);
            }
        }

        /// <summary>
        /// Hides a list of <see cref="NetworkObject"/>s from the targeted client.
        /// </summary>
        /// <remarks>
        /// Usage: Use to stop sending updates to the targeted client, "netcode invisible", for the currently visible <see cref="NetworkObject"/>s.<br />
        /// <br />
        /// Dynamically Spawned: <see cref="NetworkObject"/>s will be despawned and destroyed on the targeted client's side.<br />
        /// In-Scene Placed: <see cref="NetworkObject"/>s will only be despawned on the targeted client's side.<br />
        /// <br />
        /// See Also:<br />
        /// <see cref="NetworkHide(ulong)"/><br />
        /// <see cref="NetworkShow(ulong)"/> or <see cref="NetworkShow(List{NetworkObject}, ulong)"/><br />
        /// </remarks>
        /// <param name="networkObjects">The <see cref="NetworkObject"/>s that will become "netcode invisible" to the targeted client</param>
        /// <param name="clientId">The targeted client</param>
        public static void NetworkHide(List<NetworkObject> networkObjects, ulong clientId)
        {
            if (networkObjects == null || networkObjects.Count == 0)
            {
                NetworkLog.LogErrorServer($"At least one {nameof(NetworkObject)} has to be provided when hiding a list of {nameof(NetworkObject)}s!");
                return;
            }
            foreach (var networkObject in networkObjects)
            {
                networkObject.NetworkHide(clientId);
            }
        }

        /// <summary>
        /// Returns true if the NetworkObject is in the middle of being destroyed.
        /// </summary>
        /// <remarks>
        /// This is particularly useful when determining if something is being de-spawned
        /// normally or if it is being de-spawned because the NetworkObject/GameObject is
        /// being destroyed.
        /// </remarks>
        internal bool IsDestroying { get; private set; }

        /// <summary>
        /// Applies the despawning flag for the local instance and
        /// its child NetworkBehaviours. Private to assure this is
        /// only invoked from within OnDestroy.
        /// </summary>
        internal void SetIsDestroying()
        {
            if (IsDestroying)
            {
                return;
            }

            if (ChildNetworkBehaviours != null)
            {
                foreach (var childBehaviour in ChildNetworkBehaviours.Values)
                {
                    // Tell the childBehaviour that this NetworkObject is being destroyed.
                    // Keeping the property a private set to assure this is
                    // the only way it can be set. Only a hybrid instance that
                    // its ghost keeps alive resets it (ResetIsDestroying).
                    childBehaviour?.SetIsDestroying();
                }
            }
            IsDestroying = true;
        }

        /// <summary>
        /// Clears the despawning flag of a hybrid instance that its ghost keeps alive, and of its child NetworkBehaviours.
        /// </summary>
        internal void ResetIsDestroying()
        {
            if (ChildNetworkBehaviours != null)
            {
                foreach (var childBehaviour in ChildNetworkBehaviours.Values)
                {
                    childBehaviour?.ResetIsDestroying();
                }
            }
            IsDestroying = false;
        }

        private void OnDestroy()
        {
            SceneManager.activeSceneChanged -= CurrentlyActiveSceneChanged;

            // Apply the is destroying flag
            SetIsDestroying();

            var networkManager = NetworkManager;
            // If no NetworkManager is assigned, then just exit early
            if (!networkManager)
            {
                return;
            }

            var spawnManager = NetworkManager.SpawnManager;

            // Always attempt to remove from scene changed updates
            spawnManager?.MarkNetworkObjectAsDestroying(this);

#if UNIFIED_NETCODE
            // N4E controls this on the client, allow this if there is a ghost
            if (IsSpawned && !HasGhost && !networkManager.ShutdownInProgress)
#else
            if (IsSpawned && !networkManager.ShutdownInProgress)
#endif
            {
                // An authorized destroy is when done by the authority instance or done due to a scene event and the NetworkObject
                // was marked as destroy pending scene event (which means the destroy with scene property was set).
                var isAuthorityDestroy = m_HasAuthority || NetworkManager.DAHost || DestroyPendingSceneEvent;

                // If the NetworkObject's GameObject is still valid and the scene is still valid and loaded, then we are still valid
                var isStillValid = gameObject != null && gameObject.scene.IsValid() && gameObject.scene.isLoaded;

                // If we're not the authority and everything is valid and dynamically spawned, then the destroy is not valid.
                if (!isAuthorityDestroy && !InScenePlaced && isStillValid)
                {
                    if (networkManager.LogLevel <= LogLevel.Error)
                    {
                        if (networkManager.DistributedAuthorityMode)
                        {
                            NetworkLog.LogError($"[Invalid Destroy][{name}][NetworkObjectId:{NetworkObjectId}] Destroy a spawned {nameof(NetworkObject)} on a non-owner client is not valid during a distributed authority session. Call {nameof(Destroy)} or {nameof(Despawn)} on the client-owner instead.");
                        }
                        else
                        {
                            NetworkLog.LogErrorServer($"[Invalid Destroy][{name}][NetworkObjectId:{NetworkObjectId}] Destroy a spawned {nameof(NetworkObject)} on a non-host client is not valid. Call {nameof(Destroy)} or {nameof(Despawn)} on the server/host instead.");
                        }
                    }

                    return;
                }
            }

            if (spawnManager != null && spawnManager.SpawnedObjects.TryGetValue(NetworkObjectId, out var networkObject))
            {
                if (this == networkObject)
                {
                    spawnManager.OnDespawnObject(networkObject, false);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SpawnInternal(bool destroyWithScene, ulong ownerClientId, bool playerObject)
        {
            if (NetworkManagerOwner == null)
            {
                NetworkManagerOwner = NetworkManager.Singleton;
            }

            if (!NetworkManagerOwner.IsListening)
            {
                if (NetworkManagerOwner.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogError($"[{name}] {nameof(NetworkManagerOwner)} is not listening, start a server or host before spawning objects.");
                }
                return;
            }

            if ((!NetworkManagerOwner.IsServer && !NetworkManagerOwner.DistributedAuthorityMode) || (NetworkManagerOwner.DistributedAuthorityMode && !NetworkManagerOwner.LocalClient.IsSessionOwner && NetworkManagerOwner.LocalClientId != ownerClientId))
            {
                if (NetworkManagerOwner.DistributedAuthorityMode)
                {
                    if (NetworkManagerOwner.LogLevel <= LogLevel.Error)
                    {
                        NetworkLog.LogError($"[{name}] When distributed authority mode is enabled, you can only spawn NetworkObjects that belong to the local instance! Local instance id {NetworkManagerOwner.LocalClientId} is not the same as the assigned owner id: {ownerClientId}!");
                    }
                }
                else
                {
                    if (NetworkManagerOwner.LogLevel <= LogLevel.Error)
                    {
                        NetworkLog.LogError($"[{name}] Only server can spawn {nameof(NetworkObject)}s.");
                    }
                }
                return;
            }

            if (NetworkManagerOwner.DistributedAuthorityMode)
            {
                if (NetworkManagerOwner.LocalClient == null || !NetworkManagerOwner.IsConnectedClient || !NetworkManagerOwner.ConnectionManager.LocalClient.IsApproved)
                {
                    if (NetworkManagerOwner.LogLevel <= LogLevel.Error)
                    {
                        NetworkLog.LogError($"Cannot spawn {name} until the client is fully connected to the session!");
                    }
                    return;
                }
                if (NetworkManagerOwner.NetworkConfig.EnableSceneManagement)
                {
                    if (!NetworkManagerOwner.SceneManager.ClientSceneHandleToServerSceneHandle.ContainsKey(gameObject.scene.handle))
                    {
                        // Most likely this issue is due to an integration test
                        if (NetworkManagerOwner.LogLevel <= LogLevel.Developer)
                        {
                            NetworkLog.LogWarning($"[{name}] Failed to find scene handle {gameObject.scene.handle} for {gameObject.name}!");
                        }
                        // Just use the existing handle
                        NetworkSceneHandle = gameObject.scene.handle;
                    }
                    else
                    {
                        NetworkSceneHandle = NetworkManagerOwner.SceneManager.ClientSceneHandleToServerSceneHandle[gameObject.scene.handle];
                    }
                }
                if (DontDestroyWithOwner && !IsOwnershipDistributable)
                {
                    if (NetworkManagerOwner.LogLevel <= LogLevel.Developer)
                    {
                        NetworkLog.LogWarning($"Don't destroy with owner is set but DistributeOwnership is not set. If the owner leaves, the ownership of {name} will be set to the SessionOwner.");
                    }
                }
            }

            // Trap for runtime generated instances as this is not valid
            if (GlobalObjectIdHash == 0)
            {
                NetworkManager.Log.ErrorServer(new Context(LogLevel.Error, $"Detected {nameof(NetworkObject)} {nameof(GlobalObjectIdHash)} value of 0!" +
                    $"This is typically a sign of runtime generated network prefab assets which are not supported.").AddNetworkObject(this));
                return;
            }

            // If the initial state of the GameObject was disabled and InScenePlaced is marked,
            // then spawn it as in-scene placed.
            // Otherwise:
            // If we are marked as in-scene place, have never been spawned, and the root GameObject
            // was not disabled upon being instantiated, then treat this as a dynamically spawned
            // instance.
            if (InScenePlaced && !m_InScenePlacedDisabledByDefault && !HasBeenSpawned)
            {
                if (NetworkManagerOwner.NetworkConfig.EnableSceneManagement && NetworkManagerOwner.LogLevel <= LogLevel.Normal)
                {
                    Debug.LogWarning($"[{name}][SceneOrigin={SceneOriginHandle}] Dynamically spawning InScenePlaced network object. This can cause issues!", this);
                }

                InScenePlaced = false;
            }

            if (!NetworkManagerOwner.SpawnManager.AuthorityLocalSpawn(this, NetworkManagerOwner.SpawnManager.GetNetworkObjectId(), playerObject, ownerClientId, destroyWithScene))
            {
                if (NetworkManagerOwner.LogLevel <= LogLevel.Normal)
                {
                    NetworkLog.LogWarning($"[{name}] Failed to finish spawning!");
                }
                ResetOnDespawn();
                return;
            }

            if ((NetworkManagerOwner.DistributedAuthorityMode && NetworkManagerOwner.DAHost) || (!NetworkManagerOwner.DistributedAuthorityMode && NetworkManagerOwner.IsServer))
            {
                for (int i = 0; i < NetworkManagerOwner.ConnectedClientsList.Count; i++)
                {
                    if (NetworkManagerOwner.ConnectedClientsList[i].ClientId == NetworkManager.ServerClientId)
                    {
                        continue;
                    }
                    if (Observers.Contains(NetworkManagerOwner.ConnectedClientsList[i].ClientId))
                    {
                        NetworkManagerOwner.SpawnManager.SendSpawnCallForObject(NetworkManagerOwner.ConnectedClientsList[i].ClientId, this);
                    }
                }
            }
            else if (NetworkManagerOwner.DistributedAuthorityMode && !NetworkManagerOwner.DAHost)
            {
                // If spawning with observers or if not spawning with observers but the observer count is greater than 1 (i.e. owner/authority creating),
                // then we want to send a spawn notification.
                if (SpawnWithObservers || !SpawnWithObservers && Observers.Count > 1)
                {
                    NetworkManagerOwner.SpawnManager.SendSpawnCallForObject(NetworkManager.ServerClientId, this);
                }
            }
            else
            {
                if (NetworkManagerOwner.LogLevel <= LogLevel.Normal)
                {
                    NetworkLog.LogWarningServer($"[{name}] Ran into unknown conditional check during spawn when determining distributed authority mode or not");
                }
            }
        }

        /// <summary>
        /// This invokes <see cref="NetworkSpawnManager.InstantiateAndSpawn(NetworkObject, ulong, bool, bool, bool, Vector3, Quaternion)"/>.
        /// </summary>
        /// <param name="networkPrefab">The NetworkPrefab to instantiate and spawn.</param>
        /// <param name="networkManager">The local instance of the NetworkManager connected to an session in progress.</param>
        /// <param name="ownerClientId">The owner of the <see cref="NetworkObject"/> instance (defaults to server).</param>
        /// <param name="destroyWithScene">Whether the <see cref="NetworkObject"/> instance will be destroyed when the scene it is located within is unloaded (default is false).</param>
        /// <param name="isPlayerObject">Whether the <see cref="NetworkObject"/> instance is a player object or not (default is false).</param>
        /// <param name="forceOverride">Whether you want to force spawning the override when running as a host or server or if you want it to spawn the override for host mode and
        /// the source prefab for server. If there is an override, clients always spawn that as opposed to the source prefab (defaults to false).  </param>
        /// <param name="position">The starting poisiton of the <see cref="NetworkObject"/> instance.</param>
        /// <param name="rotation">The starting rotation of the <see cref="NetworkObject"/> instance.</param>
        /// <returns>The newly instantiated and spawned <see cref="NetworkObject"/> prefab instance.</returns>
        public static NetworkObject InstantiateAndSpawn(GameObject networkPrefab, NetworkManager networkManager, ulong ownerClientId = NetworkManager.ServerClientId, bool destroyWithScene = false, bool isPlayerObject = false, bool forceOverride = false, Vector3 position = default, Quaternion rotation = default)
        {
            var networkObject = networkPrefab.GetComponent<NetworkObject>();
            if (networkObject == null)
            {
                if (networkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogError($"The {nameof(NetworkPrefab)} {networkPrefab.name} does not have a {nameof(NetworkObject)} component!");
                }
                return null;
            }
            return networkObject.InstantiateAndSpawn(networkManager, ownerClientId, destroyWithScene, isPlayerObject, forceOverride, position, rotation);
        }

        /// <summary>
        /// This invokes <see cref="NetworkSpawnManager.InstantiateAndSpawn(NetworkObject, ulong, bool, bool, bool, Vector3, Quaternion)"/>.
        /// </summary>
        /// <param name="networkManager">The local instance of the NetworkManager connected to a session in progress.</param>
        /// <param name="ownerClientId">The owner of the <see cref="NetworkObject"/> instance (defaults to server).</param>
        /// <param name="destroyWithScene">Whether the <see cref="NetworkObject"/> instance will be destroyed when the scene it is located within is unloaded (default is false).</param>
        /// <param name="isPlayerObject">Whether the <see cref="NetworkObject"/> instance is a player object or not (default is false).</param>
        /// <param name="forceOverride">Whether you want to force spawning the override when running as a host or server or if you want it to spawn the override for host mode and
        /// the source prefab for server. If there is an override, clients always spawn that as opposed to the source prefab (defaults to false).  </param>
        /// <param name="position">The starting poisiton of the <see cref="NetworkObject"/> instance.</param>
        /// <param name="rotation">The starting rotation of the <see cref="NetworkObject"/> instance.</param>
        /// <returns>The newly instantiated and spawned <see cref="NetworkObject"/> prefab instance.</returns>
        public NetworkObject InstantiateAndSpawn(NetworkManager networkManager, ulong ownerClientId = NetworkManager.ServerClientId, bool destroyWithScene = false, bool isPlayerObject = false, bool forceOverride = false, Vector3 position = default, Quaternion rotation = default)
        {
            if (networkManager == null)
            {
                if (NetworkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogError(NetworkSpawnManager.InstantiateAndSpawnErrors[NetworkSpawnManager.InstantiateAndSpawnErrorTypes.NetworkManagerNull]);
                }
                return null;
            }

            if (!networkManager.IsListening)
            {
                if (networkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogError(NetworkSpawnManager.InstantiateAndSpawnErrors[NetworkSpawnManager.InstantiateAndSpawnErrorTypes.NoActiveSession]);
                }
                return null;
            }

            ownerClientId = networkManager.DistributedAuthorityMode ? networkManager.LocalClientId : ownerClientId;
            // We only need to check for authority when running in client-server mode
            if (!networkManager.IsServer && !networkManager.DistributedAuthorityMode)
            {
                if (networkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogError(NetworkSpawnManager.InstantiateAndSpawnErrors[NetworkSpawnManager.InstantiateAndSpawnErrorTypes.NotAuthority]);
                }
                return null;
            }

            if (networkManager.ShutdownInProgress)
            {
                if (networkManager.LogLevel <= LogLevel.Normal)
                {
                    NetworkLog.LogWarning(NetworkSpawnManager.InstantiateAndSpawnErrors[NetworkSpawnManager.InstantiateAndSpawnErrorTypes.InvokedWhenShuttingDown]);
                }
                return null;
            }

            // Verify it is actually a valid prefab
            if (!networkManager.NetworkConfig.Prefabs.Contains(gameObject))
            {
                if (networkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogError(NetworkSpawnManager.InstantiateAndSpawnErrors[NetworkSpawnManager.InstantiateAndSpawnErrorTypes.NotRegisteredNetworkPrefab]);
                }
                return null;
            }

            return networkManager.SpawnManager.InstantiateAndSpawnNoParameterChecks(this, networkManager, ownerClientId, destroyWithScene, isPlayerObject, forceOverride, position, rotation);
        }

        /// <summary>
        /// Spawns this <see cref="NetworkObject"/> across the network. Can only be called from the Server
        /// </summary>
        /// <param name="destroyWithScene">Should the object be destroyed when the scene is changed</param>
        public void Spawn(bool destroyWithScene = false)
        {
            var clientId = NetworkManager.DistributedAuthorityMode ? NetworkManager.LocalClientId : NetworkManager.ServerClientId;
            SpawnInternal(destroyWithScene, clientId, false);
        }

        /// <summary>
        /// Spawns a <see cref="NetworkObject"/> across the network with a given owner. Can only be called from server
        /// </summary>
        /// <remarks>
        /// When using a client-server or distributed authority network topology, you should take into consideration any components
        /// that might require ownership checks while running through the spawn process. To avoid issues that could arise by initially spawning
        /// without ownership, it is recommended to use <see cref="Spawn"/> first, so it is spawned as both the owner and the authority, and then use <see cref="ChangeOwnership(ulong)"/>
        /// to change the ownership to the intended client.<br />
        /// </remarks>
        /// <param name="clientId">The clientId to own the object</param>
        /// <param name="destroyWithScene">Should the object be destroyed when the scene is changed</param>
        public void SpawnWithOwnership(ulong clientId, bool destroyWithScene = false)
        {
            SpawnInternal(destroyWithScene, clientId, false);
        }

        /// <summary>
        /// Spawns a <see cref="NetworkObject"/> across the network and makes it the player object for the given client
        /// </summary>
        /// <param name="clientId">The clientId who's player object this is</param>
        /// <param name="destroyWithScene">Should the object be destroyed when the scene is changed</param>
        public void SpawnAsPlayerObject(ulong clientId, bool destroyWithScene = false)
        {
            SpawnInternal(destroyWithScene, clientId, true);
        }

        /// <summary>
        /// Despawns the <see cref="GameObject"/> of this <see cref="NetworkObject"/> and sends a destroy message for it to all connected clients.
        /// </summary>
        /// <param name="destroy">(true) the <see cref="GameObject"/> will be destroyed (false) the <see cref="GameObject"/> will persist after being despawned</param>
        public void Despawn(bool destroy = true)
        {
#if UNIFIED_NETCODE
            if (HasGhost && destroy == false)
            {
                throw new NotSupportedException("Despawn without destroy is not supported for hybrid objects.");
            }
#endif
            if (!IsSpawned)
            {
                if (NetworkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogErrorServer($"[{name}][Attempted despawn before {nameof(NetworkObject)} was spawned]");
                }
                return;
            }

            foreach (var behavior in ChildNetworkBehaviours.Values)
            {
                behavior.MarkVariablesDirty(false);
            }
            NetworkManagerOwner.SpawnManager.DespawnObject(this, destroy);
        }

        internal void SetupOnSpawn(ulong networkId, bool isPlayerObject, ulong ownerClientId, bool destroyWithScene)
        {
            NetworkObjectId = networkId;
            IsPlayerObject = isPlayerObject;
            OwnerClientId = ownerClientId;
            // When spawned, previous owner is always the first assigned owner
            PreviousOwnerId = ownerClientId;
            m_HasAuthority = NetworkManagerOwner.DistributedAuthorityMode ? OwnerClientId == NetworkManagerOwner.LocalClientId : NetworkManagerOwner.IsServer;
            m_SpawnCount++;
            IsSpawned = true;

            // If this is the player, and the client is the owner, then lock ownership by default
            if (NetworkManagerOwner.DistributedAuthorityMode && NetworkManagerOwner.LocalClientId == ownerClientId && isPlayerObject)
            {
                AddOwnershipExtended(OwnershipStatusExtended.Locked);
            }

            if (IsSpawnAuthority)
            {
                SetupObservers();
            }

            /*
             * Setup scene related settings
             */
            DestroyWithScene = InScenePlaced || destroyWithScene;
            if (InScenePlaced)
            {
                // Always check to make sure our scene of origin is properly set for in-scene placed NetworkObjects
                // Note: Always check SceneOriginHandle directly at this specific location.
                if (SceneOriginHandle.IsEmpty())
                {
                    SceneOrigin = gameObject.scene;
                }

                // If we are an in-scene placed NetworkObject and our InScenePlacedSourceGlobalObjectIdHash is set
                // then assign this to the PrefabGlobalObjectIdHash
                if (InScenePlacedSourceGlobalObjectIdHash != 0)
                {
                    PrefabGlobalObjectIdHash = InScenePlacedSourceGlobalObjectIdHash;
                }
            }
            else if (ActiveSceneSynchronization)
            {
                // Just in case it is a recycled NetworkObject, unsubscribe first
                SceneManager.activeSceneChanged -= CurrentlyActiveSceneChanged;
                SceneManager.activeSceneChanged += CurrentlyActiveSceneChanged;
            }
        }

        /// <summary>
        /// Resets this NetworkObject at the end of a session.
        /// Ensures scene objects are ready to be reused
        /// </summary>
        internal void ResetOnShutdown()
        {
            NetworkLog.InternalAssert(NetworkManager.ShutdownInProgress, "This method should only be called while the NetworkManager is shutting down");
            m_SpawnCount = 0;
            ResetOnDespawn();
        }

        internal void ResetOnDespawn()
        {
            // Always clear out the observers list when despawned
            Observers.Clear();
            m_HasAuthority = false;
            IsSpawnAuthority = false;
            IsSpawned = false;
            DeferredDespawnTick = 0;
            m_LatestParent = null;
            RemoveOwnershipExtended(OwnershipStatusExtended.Locked | OwnershipStatusExtended.Requested);
        }

        internal void SetupObservers()
        {
            NetworkLog.InternalAssert(IsSpawnAuthority, "This function should only be called on the authority.");

            if (!SpawnWithObservers)
            {
                if (NetworkManagerOwner.DistributedAuthorityMode)
                {
                    // Always add the owner/authority in DA mode even if SpawnWithObservers is false
                    // (authority should not take into consideration networkObject.CheckObjectVisibility when SpawnWithObservers is false)
                    AddObserver(OwnerClientId);
                }

                return;
            }

            // If running as a server only, then make sure to always add the server's client identifier
            if (NetworkManagerOwner.IsServer && !NetworkManagerOwner.IsHost)
            {
                AddObserver(NetworkManager.ServerClientId);
            }

            // If SpawnWithObservers is set,
            // then add all connected clients as observers
            foreach (var clientId in NetworkManagerOwner.ConnectedClientsIds)
            {
                // If CheckObjectVisibility marks this object as not visible to the client, then skip adding it as an observer
                if (!InvokeCheckObjectVisibility(clientId))
                {
                    continue;
                }
                AddObserver(clientId);
            }

            // Intentionally checking as opposed to just assigning in order to generate notification.
            if (!Observers.Contains(OwnerClientId))
            {
                // The owner only needs to always be included in DA mode.
                if (NetworkManagerOwner.DistributedAuthorityMode)
                {
                    if (NetworkManager.LogLevel <= LogLevel.Error)
                    {
                        NetworkLog.LogError($"Client-{OwnerClientId} is the owner of {name} but is not an observer! Adding owner as an observer!");
                    }
                    AddObserver(OwnerClientId);
                }
                else
                {
                    if (NetworkManager.LogLevel <= LogLevel.Developer)
                    {
                        NetworkLog.LogWarning($"Client-{OwnerClientId} is the owner of {name} but is not an observer! This may cause issues");
                    }
                }
            }
        }

        /// <summary>
        /// Removes all ownership of an object from any client. Can only be called from server
        /// </summary>
        public void RemoveOwnership()
        {
            if (!IsSpawned)
            {
                if (NetworkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogErrorServer($"[{name}][Attempted ownership removal before {nameof(NetworkObject)} was spawned]");
                }
                return;
            }
            NetworkManagerOwner.SpawnManager.RemoveOwnership(this);
        }

        /// <summary>
        /// Changes the owner of the object. Can only be called from server
        /// </summary>
        /// <param name="newOwnerClientId">The new owner clientId</param>
        public void ChangeOwnership(ulong newOwnerClientId)
        {
            if (!IsSpawned)
            {
                if (NetworkManager.LogLevel <= LogLevel.Error)
                {
                    NetworkLog.LogErrorServer($"[{name}][Attempted ownership change before {nameof(NetworkObject)} was spawned]");
                }
                return;
            }
            NetworkManagerOwner.SpawnManager.ChangeOwnership(this, newOwnerClientId, m_HasAuthority);
        }

        /// <summary>
        /// Invokes the <see cref="ChildNetworkBehaviours"/> <see cref="NetworkBehaviour.OnLostOwnership"/> and <see cref="NetworkBehaviour.OnGainedOwnership"/> events.
        /// <see cref="NetworkSpawnManager.UpdateOwnershipTable"/> is called to update the ownership in-between the two callbacks.
        /// </summary>
        internal void InvokeBehaviourOnOwnershipChanged(ulong originalOwnerClientId, ulong newOwnerClientId)
        {
            NetworkLog.InternalAssert(IsSpawned, "[{name}][Attempted behavior invoke on ownership changed before {nameof(NetworkObject)} was spawned]");

            var distributedAuthorityMode = NetworkManagerOwner.DistributedAuthorityMode;
            var isServer = NetworkManagerOwner.IsServer;
            var isPreviousOwner = originalOwnerClientId == NetworkManagerOwner.LocalClientId;
            var isNewOwner = newOwnerClientId == NetworkManagerOwner.LocalClientId;

            if (distributedAuthorityMode)
            {
                m_HasAuthority = isNewOwner;
            }

            if (distributedAuthorityMode || isPreviousOwner)
            {
                NetworkManagerOwner.SpawnManager.UpdateOwnershipTable(this, originalOwnerClientId, true);
            }

            foreach (var childBehaviour in ChildNetworkBehaviours.Values)
            {
                childBehaviour.UpdateNetworkProperties();
                if (distributedAuthorityMode || isServer || isPreviousOwner)
                {
                    try
                    {
                        childBehaviour.OnLostOwnership();
                    }
                    catch (Exception ex)
                    {
                        Debug.LogException(ex);
                    }
                }
            }

            NetworkManagerOwner.SpawnManager.UpdateOwnershipTable(this, newOwnerClientId);

            if (distributedAuthorityMode || isServer || isNewOwner)
            {
                foreach (var childBehaviour in ChildNetworkBehaviours.Values)
                {
                    if (!childBehaviour.gameObject.activeInHierarchy)
                    {
                        if (NetworkManagerOwner.LogLevel <= LogLevel.Normal)
                        {
                            NetworkLog.LogWarning($"[{name}] {childBehaviour.gameObject.name} is disabled! Netcode for GameObjects does not support disabled NetworkBehaviours! The {childBehaviour.GetType().Name} component was skipped during ownership assignment!");
                        }
                        continue;
                    }
                    childBehaviour.InternalOnGainedOwnership();
                }
            }
        }

        internal void InvokeOwnershipChanged(ulong previous, ulong next)
        {
            foreach (var child in ChildNetworkBehaviours.Values)
            {
                if (child.gameObject.activeInHierarchy)
                {
                    child.InternalOnOwnershipChanged(previous, next);
                }
                else
                {
                    if (NetworkManagerOwner.LogLevel <= LogLevel.Normal)
                    {
                        NetworkLog.LogWarning($"[{name}] {child.gameObject.name} is disabled! Netcode for GameObjects does not support disabled NetworkBehaviours! The {child.GetType().Name} component was skipped during ownership assignment!");
                    }
                }
            }
        }

        internal void InvokeSessionOwnerPromoted(bool isSessionOwner)
        {
            if (!IsSpawned)
            {
                return;
            }

            foreach (var childBehaviour in ChildNetworkBehaviours.Values)
            {
                childBehaviour.IsSessionOwner = isSessionOwner;
            }
        }

        internal void InvokeBehaviourOnNetworkObjectParentChanged(NetworkObject parentNetworkObject)
        {
            if (ChildNetworkBehaviours == null)
            {
                InitializeChildNetworkBehaviours();
            }
            foreach (var child in ChildNetworkBehaviours.Values)
            {
                // Any NetworkBehaviour that is not spawned and the associated GameObject is disabled should be
                // skipped over (i.e. not supported).
                if (!child.IsSpawned && !child.gameObject.activeInHierarchy)
                {
                    continue;
                }
                // Invoke internal notification
                child.InternalOnNetworkObjectParentChanged(parentNetworkObject);
                // Invoke public notification
                try
                {
                    child.OnNetworkObjectParentChanged(parentNetworkObject);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }

        private ulong? m_LatestParent; // What is our last set parent NetworkObject's ID?
        private Transform m_CachedParent; // What is our last set parent Transform reference?
        private bool m_CachedWorldPositionStays = true; // Used to preserve the world position stays parameter passed in TrySetParent

        // The local transform's state before a parent change. These values are used if the parent change is reverted.
        private Vector3 m_LocalPositionBeforeParentChange;
        private Quaternion m_LocalRotationBeforeParentChange;
        private Vector3 m_LocalScaleBeforeParentChange;
        private bool m_RevertingParentChange;

        private void OnBeforeTransformParentChanged()
        {
            // Skips the parent change RevertParentChange makes, so the values it restores are not overwritten.
            if (m_RevertingParentChange)
            {
                return;
            }
            var currentTransform = transform;
            m_LocalPositionBeforeParentChange = currentTransform.localPosition;
            m_LocalRotationBeforeParentChange = currentTransform.localRotation;
            m_LocalScaleBeforeParentChange = currentTransform.localScale;
        }

        /// <summary>
        /// Restores the cached parent and the local transform prior to the parent change.
        /// </summary>
        /// <remarks>
        /// Setting <see cref="Transform.parent"/> keeps the world position. That only restores the original pose when the change also kept the world position.
        /// Restoring the local transform under the cached parent works for either worldPositionStays value.
        /// </remarks>
        private void RevertParentChange()
        {
            m_RevertingParentChange = true;
            try
            {
                var currentTransform = transform;
                currentTransform.SetParent(m_CachedParent, false);
                currentTransform.localPosition = m_LocalPositionBeforeParentChange;
                currentTransform.localRotation = m_LocalRotationBeforeParentChange;
                currentTransform.localScale = m_LocalScaleBeforeParentChange;
            }
            finally
            {
                m_RevertingParentChange = false;
            }
        }

        /// <summary>
        /// With distributed authority, we need to have a way to determine if the parenting action is authorized.
        /// This is set when handling an incoming ParentSyncMessage and when running as a DAHost and a client has disconnected.
        /// </summary>
        internal bool AuthorityAppliedParenting = false;


        /// <summary>
        /// Returns the last known cached WorldPositionStays value for this NetworkObject
        /// </summary>
        /// <remarks>
        /// When parenting NetworkObjects, the optional WorldPositionStays value is cached and synchronized with clients.
        /// This method provides access to the instance relative cached value.
        /// <see cref="TrySetParent(GameObject, bool)"/>
        /// <see cref="TrySetParent(NetworkObject, bool)"/>
        /// <see cref="TrySetParent(Transform, bool)"/>
        /// </remarks>
        /// <returns><see cref="true"/> or <see cref="false"/></returns>
        public bool WorldPositionStays()
        {
            return m_CachedWorldPositionStays;
        }

        internal void SetCachedParent(Transform parentTransform)
        {
            AuthorityAppliedParenting = false;
            m_CachedParent = parentTransform;
        }

        internal Transform GetCachedParent()
        {
            return m_CachedParent;
        }

        internal ulong? GetNetworkParenting() => m_LatestParent;

        internal void SetNetworkParenting(ulong? latestParent, bool worldPositionStays)
        {
            m_LatestParent = latestParent;
            m_CachedWorldPositionStays = worldPositionStays;
        }

        internal void ClearNetworkParenting()
        {
            m_LatestParent = null;
        }

        /// <summary>
        /// Set the parent of the NetworkObject transform.
        /// </summary>
        /// <param name="parent">The new parent for this NetworkObject transform will be the child of.</param>
        /// <param name="worldPositionStays">If true, the parent-relative position, scale and rotation are modified such that the object keeps the same world space position, rotation and scale as before.</param>
        /// <returns>Whether or not re-parenting was successful.</returns>
        public bool TrySetParent(Transform parent, bool worldPositionStays = true)
        {
#if UNIFIED_NETCODE
            if (WarnIfGhostReplicatesParent(nameof(TrySetParent)))
            {
                return false;
            }
#endif
            // If we are removing ourself from a parent
            if (parent == null)
            {
                return TrySetParent((NetworkObject)null, worldPositionStays);
            }

            var networkObject = parent.GetComponent<NetworkObject>();

            // If the parent doesn't have a NetworkObjet then return false, otherwise continue trying to parent
            return networkObject == null ? false : TrySetParent(networkObject, worldPositionStays);
        }

        /// <summary>
        /// Set the parent of the NetworkObject transform.
        /// </summary>
        /// <param name="parent">The new parent for this NetworkObject transform will be the child of.</param>
        /// <param name="worldPositionStays">If true, the parent-relative position, scale and rotation are modified such that the object keeps the same world space position, rotation and scale as before.</param>
        /// <returns>Whether or not re-parenting was successful.</returns>
        public bool TrySetParent(GameObject parent, bool worldPositionStays = true)
        {
#if UNIFIED_NETCODE
            if (WarnIfGhostReplicatesParent(nameof(TrySetParent)))
            {
                return false;
            }
#endif
            // If we are removing ourself from a parent
            if (parent == null)
            {
                return TrySetParent((NetworkObject)null, worldPositionStays);
            }

            var networkObject = parent.GetComponent<NetworkObject>();

            // If the parent doesn't have a NetworkObjet then return false, otherwise continue trying to parent
            return networkObject == null ? false : TrySetParent(networkObject, worldPositionStays);
        }

        /// <summary>
        /// Used when despawning the parent, we want to preserve the cached WorldPositionStays value
        /// </summary>
        internal bool TryRemoveParentCachedWorldPositionStays()
        {
            return InternalTrySetParent(null, m_CachedWorldPositionStays);
        }

        /// <summary>
        /// Removes the parent of the NetworkObject's transform
        /// </summary>
        /// <remarks>
        /// This is a more convenient way to remove the parent without  having to cast the null value to either <see cref="GameObject"/> or <see cref="NetworkObject"/>
        /// </remarks>
        /// <param name="worldPositionStays">If true, the parent-relative position, scale and rotation are modified such that the object keeps the same world space position, rotation and scale as before.</param>
        /// <returns>True if the parent was successfully removed, false if the operation failed or the object was already parentless</returns>
        public bool TryRemoveParent(bool worldPositionStays = true)
        {
#if UNIFIED_NETCODE
            if (WarnIfGhostReplicatesParent(nameof(TryRemoveParent)))
            {
                return false;
            }
#endif
            return TrySetParent((NetworkObject)null, worldPositionStays);
        }

        /// <summary>
        /// Set the parent of the NetworkObject transform.
        /// </summary>
        /// <param name="parent">The new parent for this NetworkObject transform will be the child of.</param>
        /// <param name="worldPositionStays">If true, the parent-relative position, scale and rotation are modified such that the object keeps the same world space position, rotation and scale as before.</param>
        /// <returns>Whether or not reparenting was successful.</returns>
        public bool TrySetParent(NetworkObject parent, bool worldPositionStays = true)
        {
#if UNIFIED_NETCODE
            if (WarnIfGhostReplicatesParent(nameof(TrySetParent)) || RejectHybridWorldPositionStays(worldPositionStays))
            {
                return false;
            }
#endif
            if (!AutoObjectParentSync || !IsSpawned || !NetworkManagerOwner.IsListening)
            {
                return false;
            }

            // DANGO-TODO: Do we want to worry about ownership permissions here?
            // It wouldn't make sense to not allow parenting, but keeping this note here as a reminder.
            var isAuthority = m_HasAuthority || (AllowOwnerToParent && IsOwner);

            // If we don't have authority and we are not shutting down, then don't allow any parenting.
            // If we are shutting down and don't have authority then allow it.
            if (!isAuthority && !NetworkManagerOwner.ShutdownInProgress)
            {
                return false;
            }

            return InternalTrySetParent(parent, worldPositionStays);
        }

        internal bool InternalTrySetParent(NetworkObject parent, bool worldPositionStays = true)
        {
            if (parent && (IsSpawned ^ parent.IsSpawned) && !NetworkManager.ShutdownInProgress)
            {
                if (NetworkManager.LogLevel <= LogLevel.Developer)
                {
                    var nameOfNotSpawnedObject = IsSpawned ? $" the parent ({parent.name})" : $"the child ({name})";
                    NetworkLog.LogWarning($"[{name}] Parenting failed because {nameOfNotSpawnedObject} is not spawned!");
                }
                return false;
            }

            m_CachedWorldPositionStays = worldPositionStays;
            CurrentParent = parent;
            transform.SetParent(CurrentParent?.transform, worldPositionStays);

            return true;
        }

        private void OnTransformParentChanged()
        {
            var networkManager = NetworkManager;
            if (m_RevertingParentChange || !AutoObjectParentSync || (networkManager != null && networkManager.ShutdownInProgress))
            {
                return;
            }

#if UNIFIED_NETCODE
            // No warning: this also runs for the parent changes N4E applies.
            if (GhostReplicatesParent())
            {
                return;
            }
#endif

            if (transform.parent == m_CachedParent)
            {
                return;
            }

            if (networkManager == null || !networkManager.IsListening)
            {
                RevertParentChange();
                // We want to log at any LogLevel, since we may not have a network manager may here.
                NetworkLog.LogError($"[{name}] {nameof(networkManager)} is not listening, start a server or host before re-parenting.");
                return;
            }

            if (!IsSpawned)
            {
                AuthorityAppliedParenting = false;
                // and we are removing the parent, then go ahead and allow parenting to occur
                if (transform.parent == null)
                {
                    m_LatestParent = null;
                    SetCachedParent(null);
                    InvokeBehaviourOnNetworkObjectParentChanged(null);
                }
                else
                {
                    RevertParentChange();
                    if (networkManager.LogLevel <= LogLevel.Error)
                    {
                        NetworkLog.LogErrorServer($"[{name}] {nameof(NetworkObject)} can only be re-parented after being spawned!");
                    }
                }
                return;
            }

            // With distributed authority, we need to track "valid authoritative" parenting changes.
            // So, either the authority or AuthorityAppliedParenting is considered a "valid parenting change".
            var isParentingAuthority = m_HasAuthority || AuthorityAppliedParenting || (AllowOwnerToParent && IsOwner);
            // If we are spawned and don't have authority; reset the parent back to the cached parent and exit
            if (!isParentingAuthority)
            {
                RevertParentChange();
                if (networkManager.LogLevel <= LogLevel.Error)
                {
                    if (networkManager.DistributedAuthorityMode)
                    {
                        NetworkLog.LogError($"[{name}][Not Owner] Only the owner-authority of child {gameObject.name}'s {nameof(NetworkObject)} component can re-parent it!");
                    }
                    else
                    {
                        NetworkLog.LogError($"[{name}] Only the server can re-parent {nameof(NetworkObject)}s.");
                    }
                }
                return;
            }

#if UNIFIED_NETCODE
            // A direct Transform parent change has no worldPositionStays value. It is derived from whether the local transform was kept.
            if (HasGhost && !AuthorityAppliedParenting && !GhostObject.ParentReplication)
            {
                if (LocalTransformKeptByParentChange())
                {
                    m_CachedWorldPositionStays = false;
                }
                else if (RejectHybridWorldPositionStays(true))
                {
                    RevertParentChange();
                    return;
                }
            }
#endif

            var removeParent = false;
            var parentTransform = transform.parent;
            if (parentTransform != null)
            {
                if (!transform.parent.TryGetComponent(out NetworkObject parentObject))
                {
                    RevertParentChange();
                    AuthorityAppliedParenting = false;
                    if (networkManager.LogLevel <= LogLevel.Error)
                    {
                        NetworkLog.LogErrorServer($"[{name}] Invalid parenting, {nameof(NetworkObject)} moved under a non-{nameof(NetworkObject)} parent");
                    }
                    return;
                }
                if (!parentObject.IsSpawned)
                {
                    RevertParentChange();
                    AuthorityAppliedParenting = false;
                    if (networkManager.LogLevel <= LogLevel.Error)
                    {
                        NetworkLog.LogErrorServer($"[{name}] {nameof(NetworkObject)} can only be re-parented under another spawned {nameof(NetworkObject)}.");
                    }
                    return;
                }

                m_LatestParent = parentObject.NetworkObjectId;
#if UNIFIED_NETCODE
                if (networkManager.LogLevel <= LogLevel.Developer)
                {
                    LogHybridParentingArtifacts(parentObject);
                }
#endif
            }
            else
            {
                m_LatestParent = null;
                removeParent = m_CachedParent != null;
            }

            // This can be reset within ApplyNetworkParenting
            var authorityApplied = AuthorityAppliedParenting;
            ApplyNetworkParenting(removeParent);

            var message = new ParentSyncMessage
            {
                NetworkObjectId = NetworkObjectId,
                IsLatestParentSet = m_LatestParent != null && m_LatestParent.HasValue,
                LatestParent = m_LatestParent,
                RemoveParent = removeParent,
                AuthorityApplied = authorityApplied,
                WorldPositionStays = m_CachedWorldPositionStays,
                Position = m_CachedWorldPositionStays ? transform.position : transform.localPosition,
                Rotation = m_CachedWorldPositionStays ? transform.rotation : transform.localRotation,
                Scale = transform.localScale,
            };

            // We need to preserve the m_CachedWorldPositionStays value until after we create the message
            // in order to assure any local space values changed/reset get applied properly. If our
            // parent is null then go ahead and reset the m_CachedWorldPositionStays the default value.
            if (parentTransform == null)
            {
                m_CachedWorldPositionStays = true;
            }

            // If we're not the server, we should tell the server about this parent change
            if (!networkManager.IsServer)
            {
                // Don't send a message in DA mode if we're the only observers of this object (we're the only authority).
                if (networkManager.DistributedAuthorityMode && Observers.Count <= 1)
                {
                    return;
                }

                networkManager.ConnectionManager.SendMessage(ref message, MessageDeliveryType<ParentSyncMessage>.DefaultDelivery, NetworkManager.ServerClientId);
                return;
            }

            // Otherwise we are a Server (client-server or DAHost). Send to all observers
            foreach (var clientId in networkManager.ConnectionManager.ConnectedClientIds)
            {
                if (clientId == NetworkManager.ServerClientId)
                {
                    continue;
                }
                if (Observers.Contains(clientId))
                {
                    networkManager.ConnectionManager.SendMessage(ref message, MessageDeliveryType<ParentSyncMessage>.DefaultDelivery, clientId);
                }
            }
        }

        // We're keeping this set called OrphanChildren which contains NetworkObjects
        // because at the time we initialize/spawn NetworkObject locally, we might not have its parent replicated from the other side
        //
        // For instance, if we're spawning NetworkObject 5 and its parent is 10, what should happen if we do not have 10 yet?
        // let's say 10 is on the way to be replicated in a few frames and we could fix that parent-child relationship later.
        //
        // If you couldn't find your parent, we put you into OrphanChildren set and every time we spawn another NetworkObject locally due to replication,
        // we call CheckOrphanChildren() method and quickly iterate over OrphanChildren set and see if we can reparent/adopt one.
        internal static HashSet<NetworkObject> OrphanChildren = new HashSet<NetworkObject>();
#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnLoad() => OrphanChildren = new HashSet<NetworkObject>();
#endif

        internal bool ApplyNetworkParenting(bool removeParent = false, bool ignoreNotSpawned = false, bool orphanedChildPass = false, bool enableNotification = true)
        {
            if (!AutoObjectParentSync)
            {
                return false;
            }

#if UNIFIED_NETCODE
            // NGO does not track this parent. Applying "no parent" here would undo the parent N4E replicated.
            if (GhostReplicatesParent())
            {
                return false;
            }
#endif

            // SPECIAL CASE:
            // The ignoreNotSpawned is a special case scenario where a late joining client has joined
            // and loaded one or more scenes that contain nested in-scene placed NetworkObject children
            // yet the server's synchronization information does not indicate the NetworkObject in question
            // has a parent. Under this scenario, we want to remove the parent before spawning and setting
            // the transform values. This is the only scenario where the ignoreNotSpawned parameter is used.
            if (!IsSpawned && !ignoreNotSpawned)
            {
                return false;
            }

            // Handle the first in-scene placed NetworkObject parenting scenarios. Once the m_LatestParent
            // has been set, this will not be entered into again (i.e. the later code will be invoked and
            // users will get notifications when the parent changes).
            if (transform.parent != null && !removeParent && !m_LatestParent.HasValue && InScenePlaced)
            {
                var parentNetworkObject = transform.parent.GetComponent<NetworkObject>();

                // If parentNetworkObject is null then the parent is a GameObject without a NetworkObject component
                // attached. Under this case, we preserve the hierarchy but we don't keep track of the parenting.
                // Note: We only start tracking parenting if the user removes the child from the standard GameObject
                // parent and then re-parents the child under a GameObject with a NetworkObject component attached.
                if (parentNetworkObject == null)
                {
                    // If we are parented under a GameObject, go ahead and mark the world position stays as false
                    // so clients synchronize their transform in local space. (only for in-scene placed NetworkObjects)
                    m_CachedWorldPositionStays = false;
                    return true;
                }
                // If the parent still isn't spawned add this to the orphaned children and return false
                else if (!parentNetworkObject.IsSpawned)
                {
                    OrphanChildren.Add(this);
                    return false;
                }
                else
                {
                    // If we made it this far, go ahead and set the network parenting values
                    // with the WorldPoisitonSays value set to false
                    // Note: Since in-scene placed NetworkObjects are parented in the scene
                    // the default "assumption" is that children are parenting local space
                    // relative.
                    SetNetworkParenting(parentNetworkObject.NetworkObjectId, false);

                    // Set the cached parent
                    SetCachedParent(parentNetworkObject.transform);

                    return true;
                }
            }

            // If we are removing the parent or our latest parent is not set, then remove the parent.
            // removeParent is only set when:
            //  - The server-side NetworkObject.OnTransformParentChanged is invoked and the parent is being removed
            //  - The client-side is handling a ParentSyncMessage
            // When clients are synchronizing only the m_LatestParent.HasValue will not have a value if there is no parent
            // or a parent was removed prior to the client connecting (i.e. in-scene placed NetworkObjects)
            if (removeParent || !m_LatestParent.HasValue)
            {
                SetCachedParent(null);
                // We must use Transform.SetParent when taking WorldPositionStays into
                // consideration, otherwise just setting transform.parent = null defaults
                // to WorldPositionStays which can cause scaling issues if the parent's
                // scale is not the default (Vetctor3.one) value.
                transform.SetParent(null, m_CachedWorldPositionStays);
                if (enableNotification)
                {
                    InvokeBehaviourOnNetworkObjectParentChanged(null);
                }
                return true;
            }

            var networkManager = NetworkManager;
            // If we have a latest parent id but it hasn't been spawned yet, then add this instance to the orphanChildren
            // HashSet and return false (i.e. parenting not applied yet)
            if (m_LatestParent.HasValue && !networkManager.SpawnManager.SpawnedObjects.ContainsKey(m_LatestParent.Value))
            {
                OrphanChildren.Add(this);
                return false;
            }

            // If we made it here, then parent this instance under the parentObject
            var parentObject = networkManager.SpawnManager.SpawnedObjects[m_LatestParent.Value];

            // If we are handling an orphaned child and its parent is orphaned too, then don't parent yet.
            if (orphanedChildPass)
            {
                if (OrphanChildren.Contains(parentObject))
                {
                    return false;
                }
            }
            SetCachedParent(parentObject.transform);
            transform.SetParent(parentObject.transform, m_CachedWorldPositionStays);
            if (enableNotification)
            {
                InvokeBehaviourOnNetworkObjectParentChanged(parentObject);
            }
            return true;
        }

        internal static void CheckOrphanChildren()
        {
            var objectsToRemove = new List<NetworkObject>();
            foreach (var orphanObject in OrphanChildren)
            {
                if (orphanObject.ApplyNetworkParenting(orphanedChildPass: true))
                {
                    objectsToRemove.Add(orphanObject);
                }
            }
            foreach (var networkObject in objectsToRemove)
            {
                OrphanChildren.Remove(networkObject);
            }
        }

        internal void InvokeBehaviourNetworkPreSpawn()
        {
            var networkManager = NetworkManager;
            InitializeChildNetworkBehaviours();
            foreach (var childBehaviour in ChildNetworkBehaviours.Values)
            {
                childBehaviour.NetworkPreSpawn(ref networkManager, this);
            }
        }

        internal void InvokeBehaviourNetworkSpawn()
        {
            // Always invoke all InternalOnNetworkSpawn methods on each child NetworkBehaviour
            // ** before ** invoking OnNetworkSpawn.
            // This assures all NetworkVariables and RPC related tables have been initialized
            // prior to invoking OnNetworkSpawn so cross NetworkBehaviour:
            // - accessing of NetworkVariables will work correctly.
            // - invocation of RPCs will work properly (and not throw exception under certain scenarios)
            foreach (var childBehaviour in ChildNetworkBehaviours.Values)
            {
                if (!childBehaviour.gameObject.activeInHierarchy)
                {
                    if (NetworkManagerOwner.LogLevel <= LogLevel.Developer)
                    {
                        NetworkLog.LogWarning($"{GenerateDisabledNetworkBehaviourWarning(childBehaviour)}");
                    }
                    continue;
                }
                childBehaviour.InternalOnNetworkSpawn();
            }

            // After internally spawning, we can then invoke OnNetworkSpawn on each child NetworkBehaviour.
            foreach (var childBehaviour in ChildNetworkBehaviours.Values)
            {
                if (!childBehaviour.gameObject.activeInHierarchy)
                {
                    if (NetworkManager.LogLevel <= LogLevel.Normal)
                    {
                        NetworkLog.LogWarning($"{GenerateDisabledNetworkBehaviourWarning(childBehaviour)}");
                    }
                    continue;
                }
                childBehaviour.NetworkSpawn();
            }
        }

        internal void InvokeBehaviourNetworkPostSpawn()
        {
            foreach (var childBehaviour in ChildNetworkBehaviours.Values)
            {
                if (childBehaviour.gameObject.activeInHierarchy)
                {
                    childBehaviour.NetworkPostSpawn();
                }
            }
        }

        internal void InternalNetworkSessionSynchronized()
        {
            foreach (var childBehaviour in ChildNetworkBehaviours.Values)
            {
                if (childBehaviour.gameObject.activeInHierarchy)
                {
                    childBehaviour.NetworkSessionSynchronized();
                }
            }
        }

        internal void InternalInSceneNetworkObjectsSpawned()
        {
            foreach (var childBehaviour in ChildNetworkBehaviours.Values)
            {
                if (childBehaviour.gameObject.activeInHierarchy)
                {
                    childBehaviour.InSceneNetworkObjectsSpawned();
                }
            }
        }

        internal void InvokeBehaviourNetworkDespawn()
        {
            if (ChildNetworkBehaviours == null)
            {
                InitializeChildNetworkBehaviours();
            }
            // Invoke OnNetworkPreDespawn on all child behaviours
            foreach (var childBehaviour in ChildNetworkBehaviours.Values)
            {
                childBehaviour.InternalOnNetworkPreDespawn();
            }

            NetworkManagerOwner.SpawnManager.UpdateOwnershipTable(this, OwnerClientId, true);
            NetworkManagerOwner.SpawnManager.RemoveNetworkObjectFromSceneChangedUpdates(this);

            foreach (var childBehaviour in ChildNetworkBehaviours.Values)
            {
                childBehaviour.InternalOnNetworkDespawn();
            }
        }

        internal string GenerateDisabledNetworkBehaviourWarning(NetworkBehaviour networkBehaviour)
        {
            return $"[{name}][{networkBehaviour.GetType().Name}][{nameof(isActiveAndEnabled)}: {networkBehaviour.isActiveAndEnabled}] Disabled {nameof(NetworkBehaviour)}s will be excluded from spawning and synchronization!";
        }

        internal Dictionary<ushort, NetworkBehaviour> ChildNetworkBehaviours;

        /// <summary>
        /// TODO-UNIFIED:
        /// We should pre-calculate the index id's in the editor and save out two lists:
        /// - All <see cref="NetworkBehaviour"/> derived components in a pre-determined order.
        /// - All of the identifiers aligned with the above list
        /// Then construct the dictionar during awake.
        /// </summary>
        internal bool InitializeChildNetworkBehaviours()
        {
            ChildNetworkBehaviours = new Dictionary<ushort, NetworkBehaviour>();
            NetworkTransforms = new List<NetworkTransform>();
#if COM_UNITY_MODULES_PHYSICS || COM_UNITY_MODULES_PHYSICS2D
            NetworkRigidbodies = new List<NetworkRigidbodyBase>();
#endif

            var networkBehaviours = GetComponentsInChildren<NetworkBehaviour>(true);
            foreach (var behaviour in networkBehaviours)
            {
                // Find the first parent NetworkObject of this child
                // if it's not ourselves, this childBehaviour belongs to a different NetworkObject.
                var networkObj = behaviour.GetComponentInParent<NetworkObject>();
                if (networkObj != this)
                {
                    continue;
                }

                // Set ourselves as the NetworkObject that this behaviour belongs to and add it to the child list
                var nextIndex = (ushort)ChildNetworkBehaviours.Count;
                behaviour.SetNetworkObject(this, nextIndex);
                ChildNetworkBehaviours.Add(nextIndex, behaviour);

                var networkTransform = behaviour as NetworkTransform;
                if (networkTransform != null)
                {
                    networkTransform.IsNested = networkTransform.gameObject != gameObject;
                    NetworkTransforms.Add(networkTransform);
                }
#if COM_UNITY_MODULES_PHYSICS || COM_UNITY_MODULES_PHYSICS2D
                var rigidbodyBase = behaviour as NetworkRigidbodyBase;
                if (rigidbodyBase != null)
                {
                    NetworkRigidbodies.Add(behaviour as NetworkRigidbodyBase);
                }
#endif
            }
            return true;
        }

        /// <summary>
        /// Used when changing ownership, this will mark any owner read permission base NetworkVariables as dirty
        /// and will check if any owner write permission NetworkVariables are dirty (primarily for collections) so
        /// the new owner will get a full state update prior to changing ownership.
        /// </summary>
        /// <remarks>
        /// We have to pass in the original owner and previous owner to "reset" back to the current state of this
        /// NetworkObject in order to preserve the same ownership change flow. By the time this is invoked, the
        /// new and previous owner ids have already been set.
        /// </remarks>
        /// <param name="originalOwnerId">the owner prior to beginning the change in ownership change.</param>
        /// <param name="originalPreviousOwnerId">the previous owner prior to beginning the change in ownership change.</param>
        internal void SynchronizeOwnerNetworkVariables(ulong originalOwnerId, ulong originalPreviousOwnerId)
        {
            var currentOwnerId = OwnerClientId;
            OwnerClientId = originalOwnerId;
            PreviousOwnerId = originalPreviousOwnerId;
            foreach (var childBehaviour in ChildNetworkBehaviours.Values)
            {
                childBehaviour.MarkOwnerReadDirtyAndCheckOwnerWriteIsDirty();
            }

            // If the spawn authority of a distributed authority network topology has invoked a change in ownership,
            // then we want to invoke the NetworkBehaviourUpdate prior to changing the owner back.
            if (NetworkManager.DistributedAuthorityMode)
            {
                // Force send a state update for all owner read NetworkVariables  and any currently dirty
                // owner write NetworkVariables.
                NetworkManagerOwner.BehaviourUpdater.NetworkBehaviourUpdate(true);
            }

            // Now set the new owner and previous owner identifiers back to their original new values
            // after we run the NetworkBehaviourUpdate.
            OwnerClientId = currentOwnerId;
            PreviousOwnerId = originalOwnerId;

            // For owner read only permissions this order of operations is **particularly important** as
            // we need to first (above) mark things as dirty from the context of the original owner and
            // then second (below) we need to send the messages which requires the new owner to be set.
            // Note: Owner read only NetworkVariables do not make sense in a distributed authority topology
            // since the only instance that can write is the owner.
            if (!NetworkManager.DistributedAuthorityMode)
            {
                // Force send a state update for all owner read NetworkVariables and any currently dirty
                // owner write NetworkVariables.
                NetworkManagerOwner.BehaviourUpdater.NetworkBehaviourUpdate(true);
            }
        }

        // NGO currently guarantees that the client will receive spawn data for all objects in one network tick.
        //  Children may arrive before their parents; when they do they are stored in OrphanedChildren and then
        //  resolved when their parents arrived.  Because we don't send a partial list of spawns (yet), something
        //  has gone wrong if by the end of an update we still have unresolved orphans
        //

        // if and when we have different systems for where it is expected that orphans survive across ticks,
        //   then this warning will remind us that we need to revamp the system because then we can no longer simply
        //   spawn the orphan without its parent (at least, not when its transform is set to local coords mode)
        //   - because then you'll have children popping at the wrong location not having their parent's global position to root them
        //   - and then they'll pop to the correct location after they get the parent, and that would be not good
        internal static void VerifyParentingStatus()
        {
            if (NetworkLog.CurrentLogLevel <= LogLevel.Normal)
            {
                if (OrphanChildren.Count > 0)
                {
                    NetworkLog.LogWarning($"{nameof(NetworkObject)} ({OrphanChildren.Count}) children not resolved to parents by the end of frame");
                    if (NetworkLog.CurrentLogLevel <= LogLevel.Developer)
                    {
                        var builder = new StringBuilder();
                        builder.AppendLine("Orphaned Children:");
                        foreach (var child in OrphanChildren)
                        {
                            builder.Append($"| {child} ");
                        }
                        builder.AppendLine("|");
                        NetworkLog.LogWarning(builder.ToString());
                    }
                }
            }
        }

        /// <summary>
        /// Gets the order index of a NetworkBehaviour instance within the ChildNetworkBehaviours collection
        /// </summary>
        /// <param name="instance">The NetworkBehaviour instance to find the index for</param>
        /// <returns>
        /// The index of the NetworkBehaviour in the ChildNetworkBehaviours collection.
        /// Returns 0 if the instance is not found.
        /// </returns>
        public ushort GetNetworkBehaviourOrderIndex(NetworkBehaviour instance)
        {
            if (ChildNetworkBehaviours == null)
            {
                InitializeChildNetworkBehaviours();
            }
            return instance.NetworkBehaviourId;
        }

        /// <summary>
        /// Returns the <see cref="NetworkBehaviour"/> at the ordered index value which can be obtained using <see cref="GetNetworkBehaviourOrderIndex"/>.
        /// </summary>
        /// <param name="index">The order index value of the <see cref="NetworkBehaviour"/>.</param>
        /// <returns>The <see cref="NetworkBehaviour"/> at the ordered index value or null if it does not exist.</returns>
        public NetworkBehaviour GetNetworkBehaviourAtOrderIndex(ushort index)
        {
            if (ChildNetworkBehaviours == null)
            {
                InitializeChildNetworkBehaviours();
            }

            if (ChildNetworkBehaviours.TryGetValue(index, out var childBehaviour))
            {
                return childBehaviour;
            }

            if (NetworkLog.CurrentLogLevel <= LogLevel.Error)
            {
                NetworkLog.LogError($"{nameof(NetworkBehaviour)} index {index} was out of bounds for {name}. NetworkBehaviours must be the same, and in the same order, between server and client.");
            }
            if (NetworkLog.CurrentLogLevel <= LogLevel.Developer)
            {
                var currentKnownChildren = new StringBuilder();
                currentKnownChildren.Append($"Known child {nameof(NetworkBehaviour)}s:");
                foreach (var (id, behaviour) in ChildNetworkBehaviours)
                {
                    currentKnownChildren.Append($"[{id}] {behaviour.__getTypeName()}, ");
                }
                NetworkLog.LogInfo(currentKnownChildren.ToString());
            }
            return null;
        }

        /// <summary>
        /// The serialized representation of a NetworkObject.
        /// Used for synchronizing clients on NetworkObject spawn.
        /// </summary>
        internal struct SerializedObject
        {
            public uint Hash;
            public ulong NetworkObjectId;
            public ulong OwnerClientId;
            public ushort OwnershipFlags;

            private const ushort k_IsPlayerObject = 0x0001;
            private const ushort k_HasParent = 0x0002;
            private const ushort k_IsSceneObject = 0x0004;
            private const ushort k_HasTransform = 0x0008;
            private const ushort k_IsLatestParentSet = 0x0010;
            private const ushort k_WorldPositionStays = 0x0020;
            private const ushort k_DestroyWithScene = 0x0040;
            private const ushort k_DontDestroyWithOwner = 0x0080;
            private const ushort k_HasOwnershipFlags = 0x0100;
            private const ushort k_SyncObservers = 0x0200;
            private const ushort k_SpawnWithObservers = 0x0400;
            private const ushort k_HasInstantiationData = 0x0800;
#if UNIFIED_NETCODE
            private const ushort k_HasGhost = 0x1000;
#endif

            public bool IsPlayerObject;
            public bool HasParent;
            public bool IsSceneObject;
            public bool HasTransform;
            public bool IsLatestParentSet;
            public bool WorldPositionStays;

            /// <summary>
            /// Even though the server sends notifications for NetworkObjects that get
            /// destroyed when a scene is unloaded, we want to synchronize this so
            /// the client side can use it as part of a filter for automatically migrating
            /// to the current active scene when its scene is unloaded. (only for dynamically spawned)
            /// </summary>
            public bool DestroyWithScene;
            public bool DontDestroyWithOwner;
            public bool HasOwnershipFlags;
            public bool SyncObservers;
            public bool SpawnWithObservers;
            public bool HasInstantiationData;
#if UNIFIED_NETCODE
            public bool HasGhost;
#endif

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal ushort GetBitsetRepresentation()
            {
                ushort bitset = 0;
                if (IsPlayerObject)
                {
                    bitset |= k_IsPlayerObject;
                }
                if (HasParent)
                {
                    bitset |= k_HasParent;
                }
                if (IsSceneObject)
                {
                    bitset |= k_IsSceneObject;
                }
                if (HasTransform)
                {
                    bitset |= k_HasTransform;
                }
                if (IsLatestParentSet)
                {
                    bitset |= k_IsLatestParentSet;
                }
                if (WorldPositionStays)
                {
                    bitset |= k_WorldPositionStays;
                }
                if (DestroyWithScene)
                {
                    bitset |= k_DestroyWithScene;
                }
                if (DontDestroyWithOwner)
                {
                    bitset |= k_DontDestroyWithOwner;
                }
                if (HasOwnershipFlags)
                {
                    bitset |= k_HasOwnershipFlags;
                }
                if (SyncObservers)
                {
                    bitset |= k_SyncObservers;
                }
                if (SpawnWithObservers)
                {
                    bitset |= k_SpawnWithObservers;
                }

                if (HasInstantiationData)
                {
                    bitset |= k_HasInstantiationData;
                }

#if UNIFIED_NETCODE
                if (HasGhost)
                {
                    bitset |= k_HasGhost;
                }

#endif
                return bitset;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal void SetStateFromBitset(ushort bitset)
            {
                IsPlayerObject = (bitset & k_IsPlayerObject) != 0;
                HasParent = (bitset & k_HasParent) != 0;
                IsSceneObject = (bitset & k_IsSceneObject) != 0;
                HasTransform = (bitset & k_HasTransform) != 0;
                IsLatestParentSet = (bitset & k_IsLatestParentSet) != 0;
                WorldPositionStays = (bitset & k_WorldPositionStays) != 0;
                DestroyWithScene = (bitset & k_DestroyWithScene) != 0;
                DontDestroyWithOwner = (bitset & k_DontDestroyWithOwner) != 0;
                HasOwnershipFlags = (bitset & k_HasOwnershipFlags) != 0;
                SyncObservers = (bitset & k_SyncObservers) != 0;
                SpawnWithObservers = (bitset & k_SpawnWithObservers) != 0;
                HasInstantiationData = (bitset & k_HasInstantiationData) != 0;
#if UNIFIED_NETCODE
                HasGhost = (bitset & k_HasGhost) != 0;
#endif
            }

            // When handling the initial synchronization of NetworkObjects,
            // this will be populated with the known observers.
            public ulong[] Observers;

            //If(Metadata.HasParent)
            public ulong ParentObjectId;

            //If(Metadata.HasTransform)
            public struct TransformData : INetworkSerializeByMemcpy
            {
                public Vector3 Position;
                public Quaternion Rotation;
                public Vector3 Scale;
            }

            public TransformData Transform;

            public ulong? LatestParent;

            public NetworkObject OwnerObject;
            public ulong TargetClientId;

            public NetworkSceneHandle NetworkSceneHandle;

            internal int SynchronizationDataSize;

            public void Serialize(FastBufferWriter writer)
            {
                if (OwnerObject.NetworkManagerOwner.DistributedAuthorityMode)
                {
                    HasOwnershipFlags = true;
                    SpawnWithObservers = OwnerObject.SpawnWithObservers;
                }

                writer.WriteValueSafe(GetBitsetRepresentation());
                writer.WriteValueSafe(Hash);
                BytePacker.WriteValueBitPacked(writer, NetworkObjectId);
                BytePacker.WriteValueBitPacked(writer, OwnerClientId);

                if (HasParent)
                {
                    BytePacker.WriteValueBitPacked(writer, ParentObjectId);
                    if (IsLatestParentSet)
                    {
                        BytePacker.WriteValueBitPacked(writer, LatestParent.Value);
                    }
                }

                if (HasOwnershipFlags)
                {
                    writer.WriteValueSafe(OwnershipFlags);
                }

                if (SyncObservers)
                {
                    BytePacker.WriteValuePacked(writer, Observers.Length);
                    foreach (var observer in Observers)
                    {
                        BytePacker.WriteValuePacked(writer, observer);
                    }
                }

                var writeSize = 0;
                writeSize += HasTransform ? FastBufferWriter.GetWriteSize<TransformData>() : 0;
                writeSize += FastBufferWriter.GetWriteSize<int>();

                if (!writer.TryBeginWrite(writeSize))
                {
                    throw new OverflowException("Could not serialize SceneObject: Out of buffer space.");
                }

                if (HasTransform)
                {
                    writer.WriteValue(Transform);
                }

                // The NetworkSceneHandle is the server-side relative
                // scene handle that the NetworkObject resides in.
                if (OwnerObject.NetworkManagerOwner.DistributedAuthorityMode)
                {
                    writer.WriteValue(OwnerObject.NetworkSceneHandle);
                }
                else
                {
                    writer.WriteValue(OwnerObject.GetSceneOriginHandle());
                }

                // write placeholder for serialized data size.
                // Can't be bitpacked because we don't know the value until we calculate it later
                var positionBeforeSynchronizing = writer.Position;
                writer.WriteLengthSafe(0);
                var sizeToSkipCalculationPosition = writer.Position;

                if (HasInstantiationData)
                {
                    writer.WriteValueSafe(OwnerObject.InstantiationData);
                }

                // Synchronize NetworkVariables and NetworkBehaviours
                var bufferSerializer = new BufferSerializer<BufferSerializerWriter>(new BufferSerializerWriter(writer));
                OwnerObject.SynchronizeNetworkBehaviours(ref bufferSerializer, TargetClientId);

                var currentPosition = writer.Position;
                // Write the total number of bytes written for synchronization data.
                writer.Seek(positionBeforeSynchronizing);
                // We want the size of everything after our size to skip calculation position
                var size = currentPosition - sizeToSkipCalculationPosition;
                writer.WriteLengthSafe(size);
                // seek back to the head of the writer.
                writer.Seek(currentPosition);
            }

            public void Deserialize(FastBufferReader reader)
            {
                reader.ReadValueSafe(out ushort bitset);
                SetStateFromBitset(bitset);
                reader.ReadValueSafe(out Hash);
                ByteUnpacker.ReadValueBitPacked(reader, out NetworkObjectId);
                ByteUnpacker.ReadValueBitPacked(reader, out OwnerClientId);

                if (HasParent)
                {
                    ByteUnpacker.ReadValueBitPacked(reader, out ParentObjectId);
                    if (IsLatestParentSet)
                    {
                        ByteUnpacker.ReadValueBitPacked(reader, out ulong latestParent);
                        LatestParent = latestParent;
                    }
                }

                if (HasOwnershipFlags)
                {
                    reader.ReadValueSafe(out OwnershipFlags);
                }

                if (SyncObservers)
                {
                    var observerCount = 0;
                    var observerId = (ulong)0;
                    ByteUnpacker.ReadValuePacked(reader, out observerCount);
                    Observers = new ulong[observerCount];
                    for (int i = 0; i < observerCount; i++)
                    {
                        ByteUnpacker.ReadValuePacked(reader, out observerId);
                        Observers[i] = observerId;
                    }
                }

                var readSize = 0;
                readSize += HasTransform ? FastBufferWriter.GetWriteSize<TransformData>() : 0;
                readSize += FastBufferWriter.GetWriteSize<int>();

                // Try to begin reading the remaining bytes
                if (!reader.TryBeginRead(readSize))
                {
                    throw new OverflowException("Could not deserialize SceneObject: Reading past the end of the buffer");
                }

                if (HasTransform)
                {
                    reader.ReadValue(out Transform);
                }

                // The NetworkSceneHandle is the server-side relative
                // scene handle that the NetworkObject resides in.
                reader.ReadValue(out NetworkSceneHandle);

                // Read the size of the remaining synchronization data
                // This data will be read in AddSceneObject()
                reader.ReadAndValidateSectionLength(out SynchronizationDataSize);
            }
        }

        /// <summary>
        /// Handles synchronizing NetworkVariables and custom synchronization data for NetworkBehaviours.
        /// </summary>
        /// <remarks>
        /// This is where we determine how much data is written after the associated NetworkObject in order to recover
        /// from a failed instantiated NetworkObject without completely disrupting client synchronization.
        /// </remarks>
        internal void SynchronizeNetworkBehaviours<T>(ref BufferSerializer<T> serializer, ulong targetClientId = 0) where T : IReaderWriter
        {
            if (serializer.IsWriter)
            {
                var writer = serializer.GetFastBufferWriter();

                // Synchronize NetworkVariables
                foreach (var childBehaviour in ChildNetworkBehaviours.Values)
                {
                    childBehaviour.InitializeVariables();
                    childBehaviour.WriteNetworkVariableData(writer, targetClientId);
                }

                // Reserve the NetworkBehaviour synchronization count position
                var networkBehaviourCountPosition = writer.Position;
                writer.WriteValueSafe((byte)0);

                // Parse through all NetworkBehaviours and any that return true
                // had additional synchronization data written.
                // (See notes for reading/deserialization below)
                var synchronizationCount = (byte)0;
                foreach (var childBehaviour in ChildNetworkBehaviours.Values)
                {
                    if (childBehaviour.Synchronize(ref serializer, targetClientId))
                    {
                        synchronizationCount++;
                    }
                }

                var currentPosition = writer.Position;
                // Write the number of NetworkBehaviours synchronized
                writer.Seek(networkBehaviourCountPosition);
                writer.WriteValueSafe(synchronizationCount);
                // seek back to the position after writing NetworkVariable and NetworkBehaviour
                // synchronization data.
                writer.Seek(currentPosition);
            }
            else
            {
                var reader = serializer.GetFastBufferReader();

                // Apply the network variable synchronization data
                foreach (var behaviour in ChildNetworkBehaviours.Values)
                {
                    behaviour.InitializeVariables();
                    behaviour.SetNetworkVariableData(reader, targetClientId);
                }

                // Read the number of NetworkBehaviours to synchronize
                reader.ReadValueSafe(out byte numberSynchronized);

                // If a NetworkBehaviour writes synchronization data, it will first
                // write its NetworkBehaviourId so when deserializing the client-side
                // can find the right NetworkBehaviour to deserialize the synchronization data.
                for (int i = 0; i < numberSynchronized; i++)
                {
                    reader.ReadValueSafe(out ushort networkBehaviourId);
                    var networkBehaviour = GetNetworkBehaviourAtOrderIndex(networkBehaviourId);
                    if (networkBehaviour == null)
                    {
                        reader.ReadAndValidateSectionLength(out var sizeToSkip);
                        reader.Seek(reader.Position + sizeToSkip);
                        continue;
                    }
                    networkBehaviour.Synchronize(ref serializer, targetClientId);
                }
            }
        }

        /// <summary>
        /// Creates a <see cref="SerializedObject"/> on an authority client.
        /// Used to synchronize <see cref="NetworkObject"/> state to a non-authority client.
        /// </summary>
        /// <remarks>This function is the authority mirror of <see cref="DeserializeAndSpawnObject"/></remarks>
        internal SerializedObject SerializeSpawnedObject(ulong targetClientId = NetworkManager.ServerClientId, bool syncObservers = false)
        {
            var obj = new SerializedObject
            {
#if UNIFIED_NETCODE
                // The ghost's spawn carries its own parent.
                HasParent = transform.parent != null && !GhostReplicatesParent(),
#else
                HasParent = transform.parent != null,
#endif
                WorldPositionStays = m_CachedWorldPositionStays,
                NetworkObjectId = NetworkObjectId,
                OwnerClientId = OwnerClientId,
                IsPlayerObject = IsPlayerObject,
                IsSceneObject = InScenePlaced,
                DestroyWithScene = DestroyWithScene,
                DontDestroyWithOwner = DontDestroyWithOwner,
                HasOwnershipFlags = NetworkManagerOwner.DistributedAuthorityMode,
                OwnershipFlags = (ushort)Ownership,
                SyncObservers = syncObservers,
                Observers = syncObservers ? Observers.ToArray() : null,
                NetworkSceneHandle = NetworkSceneHandle,
                Hash = CheckForGlobalObjectIdHashOverride(),
                OwnerObject = this,
                TargetClientId = targetClientId,
                HasInstantiationData = InstantiationData != null && InstantiationData.Length > 0,
#if UNIFIED_NETCODE
                HasGhost = HasGhost,
#endif
            };

            // Handle Parenting
            if (!AlwaysReplicateAsRoot && obj.HasParent)
            {
                var parentNetworkObject = transform.parent.GetComponent<NetworkObject>();

                if (parentNetworkObject)
                {
                    obj.ParentObjectId = parentNetworkObject.NetworkObjectId;
                    obj.LatestParent = GetNetworkParenting();
                    obj.IsLatestParentSet = obj.LatestParent != null && obj.LatestParent.HasValue;
                }
            }

            if (IncludeTransformWhenSpawning == null || IncludeTransformWhenSpawning(OwnerClientId))
            {
                obj.HasTransform = SynchronizeTransform;

                // We start with the default AutoObjectParentSync values to determine which transform space we will
                // be synchronizing clients with.
                var syncRotationPositionLocalSpaceRelative = obj.HasParent && !m_CachedWorldPositionStays;
                var syncScaleLocalSpaceRelative = obj.HasParent && !m_CachedWorldPositionStays;

                // If auto object synchronization is turned off
                if (!AutoObjectParentSync)
                {
                    // We always synchronize position and rotation world space relative
                    syncRotationPositionLocalSpaceRelative = false;
                    // Scale is special, it synchronizes local space relative if it has a
                    // parent since applying the world space scale under a parent with scale
                    // will result in the improper scale for the child
                    syncScaleLocalSpaceRelative = obj.HasParent;
                }

                obj.Transform = new SerializedObject.TransformData
                {
                    // If we are parented and we have the m_CachedWorldPositionStays disabled, then use local space
                    // values as opposed world space values.
                    Position = syncRotationPositionLocalSpaceRelative ? transform.localPosition : transform.position,
                    Rotation = syncRotationPositionLocalSpaceRelative ? transform.localRotation : transform.rotation,

                    // We only use the lossyScale if the NetworkObject has a parent. Multi-generation nested children scales can
                    // impact the final scale of the child NetworkObject in question. The solution is to use the lossy scale
                    // which can be thought of as "world space scale".
                    // More information:
                    // https://docs.unity3d.com/ScriptReference/Transform-lossyScale.html
                    Scale = syncScaleLocalSpaceRelative ? transform.localScale : transform.lossyScale,
                };
            }
            return obj;
        }

        /// <summary>
        /// Does a non-authority local spawn of a given <see cref="SerializedObject"/>.
        /// This occurs when the client is approved, a new object is spawned by an authority, or during a scene transition.
        /// </summary>
        /// <remarks>This function is the non-authority mirror of <see cref="SerializeSpawnedObject"/></remarks>
        /// <param name="serializedObject">Deserialized data received from the authority for this <see cref="NetworkObject"/></param>
        /// <param name="reader">FastBufferReader for any additional data sent with this object on spawn.</param>
        /// <param name="networkManager">NetworkManager instance.</param>
        /// <param name="invokedByMessage">will be true if invoked by CreateObjectMessage</param>
        /// <returns>The deserialized NetworkObject or null if deserialization failed</returns>
        [return: MaybeNull]
        internal static NetworkObject DeserializeAndSpawnObject(in SerializedObject serializedObject, FastBufferReader reader, NetworkManager networkManager, bool invokedByMessage = false)
        {
            var endOfSynchronizationData = reader.Position + serializedObject.SynchronizationDataSize;

            if (serializedObject.NetworkObjectId == default)
            {
                NetworkLog.LogErrorServer(new Context(LogLevel.Error, $"Received spawn request with invalid {nameof(NetworkObjectId)}. This should not happen!").AddInfo(nameof(NetworkObjectId), serializedObject.NetworkObjectId).AddInfo(nameof(GlobalObjectIdHash), serializedObject.Hash));
                reader.Seek(endOfSynchronizationData);
                return null;
            }

            // Do the SpawnManager parts of the object spawn
            var succeeded = networkManager.SpawnManager.NonAuthorityLocalSpawn(in serializedObject, out var networkObject, reader, serializedObject.DestroyWithScene);

            // Process any deferred messages once the object is 100% finished spawning
            // Ensure this is done whether the spawn succeeds or fails
            networkManager.DeferredMessageManager.ProcessTriggers(IDeferredNetworkMessageManager.TriggerType.OnSpawn, serializedObject.NetworkObjectId);

            // Ensure that the buffer is completely reset
            if (reader.Position != endOfSynchronizationData)
            {
                if (networkManager.LogLevel <= LogLevel.Normal)
                {
                    var networkObjectName = networkObject != null ? networkObject.name : "null";
                    NetworkLog.LogWarning($"[{networkObjectName}][Deserialize][{nameof(NetworkBehaviour)}Synchronization][Size mismatch] Expected: {endOfSynchronizationData} Currently At: {reader.Position}!");
                }
                reader.Seek(endOfSynchronizationData);
            }

            // If the SpawnManager spawn doesn't succeed, be sure to clean up
            if (!succeeded)
            {
                // If the networkObject was created but the spawn failed, the created object needs to be destroyed
                if (networkObject != null)
                {
                    Destroy(networkObject.gameObject);
                }

                return null;
            }

            if (serializedObject.SyncObservers)
            {
                foreach (var observer in serializedObject.Observers)
                {
                    networkObject.AddObserver(observer);
                }
            }

            if (networkManager.DistributedAuthorityMode)
            {
                networkObject.SpawnWithObservers = serializedObject.SpawnWithObservers;
            }

            // If this was not invoked by a message handler, we are in distributed authority mode, and we are spawning with observers or
            // we are an observer (in case SpawnWithObservers is false)
            if (networkManager.DistributedAuthorityMode && (!invokedByMessage || networkObject.IsPlayerObject) &&
                (networkObject.SpawnWithObservers || networkObject.Observers.Contains(networkManager.LocalClientId)))
            {
                if (networkManager.LocalClient != null && networkManager.LocalClient.PlayerObject != null)
                {
                    var playerObject = networkManager.LocalClient.PlayerObject;
                    if (networkObject.IsPlayerObject)
                    {
                        // If it is another player, then make sure the local player is aware of the player
                        playerObject.AddObserver(networkObject.OwnerClientId);
                    }

                    // Assure the local player has observability
                    networkObject.AddObserver(playerObject.OwnerClientId);

                    // If it is a player object, then add it to all known spawned NetworkObjects that spawn with observers
                    if (networkObject.IsPlayerObject)
                    {
                        foreach (var netObject in networkManager.SpawnManager.SpawnedObjects)
                        {
                            if (netObject.Value.SpawnWithObservers)
                            {
                                netObject.Value.AddObserver(networkObject.OwnerClientId);
                            }
                        }
                    }

                    // Only add all other players as observers if we are spawning with observers,
                    // otherwise user controls via NetworkShow.
                    if (networkObject.SpawnWithObservers)
                    {
                        // Add all known players to the observers list if they don't already exist
                        foreach (var player in networkManager.SpawnManager.PlayerObjects)
                        {
                            networkObject.AddObserver(player.OwnerClientId);
                        }
                    }
                }
            }
            return networkObject;
        }

        /// <summary>
        /// If AutoSynchActiveScene is enabled, then this is the callback that handles updating
        /// a NetworkObject's scene information.
        /// </summary>
        /// <remarks>
        /// Should only be used for dynamically spawned NetworkObjects
        /// </remarks>
        private void CurrentlyActiveSceneChanged(Scene current, Scene next)
        {
            // Early exit if the NetworkObject is not spawned, is an in-scene placed NetworkObject,
            // or the NetworkManager is shutting down.
            if (!IsSpawned || NetworkManagerOwner.ShutdownInProgress || InScenePlaced)
            {
                return;
            }
            // This check is here in the event a user wants to disable this for some reason but also wants
            // the NetworkObject to synchronize to changes in the currently active scene at some later time.
            if (ActiveSceneSynchronization)
            {
                // Only dynamically spawned NetworkObjects that are not already in the newly assigned active scene will migrate
                // and update their scene handles
                if (gameObject.scene != next && gameObject.transform.parent == null)
                {
                    SceneManager.MoveGameObjectToScene(gameObject, next);
                    SceneChangedUpdate(next);
                }
            }
        }

        /// <summary>
        /// Handles updating the NetworkObject's tracked scene handles
        /// </summary>
        internal void SceneChangedUpdate(Scene scene, bool notify = false)
        {
            // Avoiding edge case scenarios, if not spawned or no NetworkSceneManager exit early
            if (!IsSpawned || NetworkManagerOwner.SceneManager == null)
            {
                return;
            }

            // Don't create notification if there is a scene event in progress.
            if (NetworkManagerOwner.SceneManager.IsSceneEventInProgress())
            {
                return;
            }

            SceneOriginHandle = scene.handle;

            // non-authority needs to update the NetworkSceneHandle
            if (!m_HasAuthority && NetworkManagerOwner.SceneManager.ClientSceneHandleToServerSceneHandle.ContainsKey(SceneOriginHandle))
            {
                NetworkSceneHandle = NetworkManagerOwner.SceneManager.ClientSceneHandleToServerSceneHandle[SceneOriginHandle];
            }
            else if (m_HasAuthority)
            {
                // Since the authority is the source of truth for the NetworkSceneHandle,
                // the NetworkSceneHandle is the same as the SceneOriginHandle.
                if (NetworkManagerOwner.DistributedAuthorityMode && NetworkManagerOwner.SceneManager.ClientSceneHandleToServerSceneHandle.ContainsKey(SceneOriginHandle))
                {
                    NetworkSceneHandle = NetworkManagerOwner.SceneManager.ClientSceneHandleToServerSceneHandle[SceneOriginHandle];
                }
                else
                {
                    NetworkSceneHandle = SceneOriginHandle;
                }
            }
            // Otherwise, the client did not find the client to server scene handle
            else if (NetworkManagerOwner.LogLevel <= LogLevel.Developer)
            {
                // There could be a scenario where a user has some client-local scene loaded that they migrate the NetworkObject
                // into, but that scenario seemed very edge case and under most instances a user should be notified that this
                // server - client scene handle mismatch has occurred. It also seemed pertinent to make the message replicate to
                // the server-side too.
                NetworkLog.LogWarningServer($"[Client-{NetworkManagerOwner.LocalClientId}][{name}] Server - " +
                    $"client scene mismatch detected! Client-side scene handle ({SceneOriginHandle}) for scene ({gameObject.scene.name})" +
                    $"has no associated server side (network) scene handle!");
            }
            try
            {
                OnMigratedToNewScene?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }

            // Only the authority side will notify clients of non-parented NetworkObject scene changes
            if (m_HasAuthority && notify && !transform.parent)
            {
                NetworkManagerOwner.SceneManager.NotifyNetworkObjectSceneChanged(this);
            }
        }

#if UNIFIED_NETCODE

#if DEBUG_ENABLE_DISABLE
        private void OnEnable()
        {
            Debug.Log("Enabled!");
        }

        private void OnDisable()
        {
            Debug.Log("Disabled!");
            if (IsSpawned || HasGhost)
            {
                if (HasGhost && GhostObject.IsPrefab())
                {
                    return;
                }
                gameObject.SetActive(true);
            }

            try
            {
                throw new Exception("Disabled trap!");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{name}][{ex.Message}] Callstack:\n{ex.StackTrace}");
            }
        }
#endif

        private void Start()
        {
            InitGhost();
        }
        [SerializeField]
        [HideInInspector]
        internal NetworkObjectBridge NetworkObjectBridge;

        internal const string NotRegisteredWithoutSessionWarning = "Did not register because there is no session in progress!";

        private void InitGhost()
        {
            // Note: If hybrid prefabs are created prior to any NetworkManager instances,
            // then the next line throws and exception. This avoids that issue.
            // We might come up with some global way to verify if we are running integration
            // tests and add additional logic within to determine if we should log an error
            // or not.
            if (NetworkManager == null)
            {
                return;
            }

            if (!HasGhost || !NetworkObjectBridge || GhostObject.IsPrefab())
            {
                // Nothing to register
                return;
            }

            if (!NetworkManager.IsListening)
            {
                if (NetworkManager.LogLevel == LogLevel.Developer)
                {
                    Debug.LogWarning($"[{nameof(NetworkObject)}][{name}] {NotRegisteredWithoutSessionWarning}");
                }
                return;
            }

            // All instances with Ghosts are automatically registered
            if (NetworkManager.LogLevel == LogLevel.Developer)
            {
                Debug.Log($"[{nameof(NetworkObject)}] GhostBridge {name} detected and instantiated.");
            }
            if (GhostObject.WasInitialized && NetworkObjectBridge.NetworkObjectId.Value != 0)
            {
                NetworkManager.SpawnManager.GhostSpawnManager.RegisterGhostBridge(NetworkObjectBridge.NetworkObjectId.Value, this);
            }
        }
#endif

        /// <summary>
        /// Update
        /// Detects if a NetworkObject's scene has changed for both server and client instances
        /// </summary>
        /// <remarks>
        /// About In-Scene Placed NetworkObjects:
        /// Since the same scene can be loaded more than once and in-scene placed NetworkObjects GlobalObjectIdHash
        /// values are only unique to the scene asset itself (and not per scene instance loaded), we will not be able
        /// to add this same functionality to in-scene placed NetworkObjects until we have a way to generate
        /// per-NetworkObject-instance unique GlobalObjectIdHash values for in-scene placed NetworkObjects.
        /// </remarks>
        internal bool UpdateForSceneChanges()
        {
            // Early exit if SceneMigrationSynchronization is disabled,
            // the NetworkManager is shutting down, the NetworkObject is not spawned, it is an in-scene placed
            // NetworkObject, or the GameObject's current scene handle is the same as the SceneOriginHandle
            if (!SceneMigrationSynchronization || !IsSpawned || NetworkManagerOwner.ShutdownInProgress ||
                !NetworkManagerOwner.NetworkConfig.EnableSceneManagement || InScenePlaced || !gameObject)
            {
                // Stop checking for a scene migration
                return false;
            }
            else if (gameObject.scene.handle != SceneOriginHandle)
            {
                // If the scene handle has changed, then update and send notification
                SceneChangedUpdate(gameObject.scene, true);
            }

            // Return true (continue checking for scene migration)
            return true;
        }

        /// <summary>
        /// Client-Server: Only applies to spawn authority (i.e. Server)
        /// Distributed Authority: Applies to all clients since they all have spawn authority.
        /// Will return the registered source NetworkPrefab's GlobalObjectIdHash if one exists.
        /// Server and Clients will always return the NetworkObject's GlobalObjectIdHash.
        /// </summary>
        /// <returns>appropriate hash value</returns>
        internal uint CheckForGlobalObjectIdHashOverride()
        {
            var networkManager = NetworkManager;
            if (networkManager.IsServer || networkManager.DistributedAuthorityMode)
            {
                if (networkManager.PrefabHandler.ContainsHandler(this))
                {
                    var globalObjectIdHash = networkManager.PrefabHandler.GetSourceGlobalObjectIdHash(GlobalObjectIdHash);
                    return globalObjectIdHash == 0 ? GlobalObjectIdHash : globalObjectIdHash;
                }

                // If scene management is disabled and this is an in-scene placed NetworkObject then go ahead
                // and send the InScenePlacedSourcePrefab's GlobalObjectIdHash value (i.e. what to dynamically spawn)
                if (!networkManager.NetworkConfig.EnableSceneManagement && InScenePlaced && InScenePlacedSourceGlobalObjectIdHash != 0)
                {
                    return InScenePlacedSourceGlobalObjectIdHash;
                }

                // If the PrefabGlobalObjectIdHash is a non-zero value and the GlobalObjectIdHash value is
                // different from the PrefabGlobalObjectIdHash value, then the NetworkObject instance is
                // an override for the original network prefab (i.e. PrefabGlobalObjectIdHash)
                if (!InScenePlaced && GlobalObjectIdHash != PrefabGlobalObjectIdHash)
                {
                    // If the PrefabGlobalObjectIdHash is already populated (i.e. InstantiateAndSpawn used), then return this
                    if (PrefabGlobalObjectIdHash != 0)
                    {
                        return PrefabGlobalObjectIdHash;
                    }
                    // For legacy manual instantiation and spawning, check the OverrideToNetworkPrefab for a possible match
                    if (networkManager.NetworkConfig.Prefabs.OverrideToNetworkPrefab.TryGetValue(GlobalObjectIdHash, out var overrideHash))
                    {
                        return overrideHash;
                    }
                }
            }
            return GlobalObjectIdHash;
        }

        /// <summary>
        /// Removes a NetworkBehaviour from the ChildNetworkBehaviours list when destroyed
        /// while the NetworkObject is still spawned.
        /// </summary>
        internal void OnNetworkBehaviourDestroyed(NetworkBehaviour networkBehaviour)
        {
            if (networkBehaviour.IsSpawned && IsSpawned)
            {
                // Only log this warning if we are not shutting down.
                if (!NetworkManagerOwner.ShutdownInProgress && NetworkManagerOwner.LogLevel <= LogLevel.Developer)
                {
                    NetworkLog.LogWarning($"{nameof(NetworkBehaviour)}-{networkBehaviour.name} is being destroyed while {nameof(NetworkObject)}-{name} is still spawned! (could break state synchronization)");
                }
                ChildNetworkBehaviours.Remove(networkBehaviour.NetworkBehaviourId);
            }
        }
    }
}
