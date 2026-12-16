#if COM_UNITY_MODULES_ANIMATION
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Netcode.Runtime;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor.Animations;
#endif

namespace Unity.Netcode.Components
{
    internal class NetworkAnimatorStateChangeHandler : INetworkUpdateSystem
    {
        private readonly NetworkAnimator m_NetworkAnimator;
        private readonly bool m_IsServer;

        /// <summary>
        /// This removes sending RPCs from within RPCs when the
        /// server is forwarding updates from clients to clients
        /// As well this handles newly connected client synchronization
        /// of the existing Animator's state.
        /// </summary>
        private void FlushMessages()
        {
            foreach (var animationUpdate in m_SendAnimationUpdates)
            {

                if (m_NetworkAnimator.DistributedAuthorityMode)
                {
                    m_NetworkAnimator.SendAnimStateRpc(animationUpdate.AnimationMessage);
                }
                else
                {
                    m_NetworkAnimator.SendClientAnimStateRpc(animationUpdate.AnimationMessage, animationUpdate.RpcParams);
                }
            }

            m_SendAnimationUpdates.Clear();

            foreach (var sendEntry in m_SendParameterUpdates)
            {
                if (m_NetworkAnimator.DistributedAuthorityMode)
                {
                    m_NetworkAnimator.SendParametersUpdateRpc(sendEntry.ParametersUpdateMessage);
                }
                else
                {
                    m_NetworkAnimator.SendClientParametersUpdateRpc(sendEntry.ParametersUpdateMessage, sendEntry.RpcParams);
                }
            }
            m_SendParameterUpdates.Clear();

            foreach (var sendEntry in m_SendTriggerUpdates)
            {
                if (m_NetworkAnimator.DistributedAuthorityMode)
                {
                    m_NetworkAnimator.SendAnimTriggerRpc(sendEntry.AnimationTriggerMessage);
                }
                else
                {
                    if (!sendEntry.SendToServer)
                    {
                        m_NetworkAnimator.SendClientAnimTriggerRpc(sendEntry.AnimationTriggerMessage, sendEntry.RpcParams);
                    }
                    else
                    {
                        m_NetworkAnimator.SendServerAnimTriggerRpc(sendEntry.AnimationTriggerMessage);
                    }
                }
            }
            m_SendTriggerUpdates.Clear();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool HasAuthority()
        {
            var isServerAuthority = m_NetworkAnimator.IsServerAuthoritative();
            return (!isServerAuthority && m_NetworkAnimator.IsOwner) || (isServerAuthority && (m_NetworkAnimator.IsServer));
        }

        /// <inheritdoc />
        public void NetworkUpdate(NetworkUpdateStage updateStage)
        {
            switch (updateStage)
            {
                case NetworkUpdateStage.PreUpdate:
                    {
                        // NOTE: This script has an order of operations requirement where
                        // the authority and/or server will flush messages first, parameter updates are applied
                        // for all instances, and then only the authority will check for animator changes. Changing
                        // the order could cause timing related issues.

                        var hasAuthority = HasAuthority();
                        // Only the authority or the server will send messages
                        // The only exception is server authoritative and owners that are sending animation triggers.
                        if (hasAuthority || m_IsServer || (m_NetworkAnimator.IsServerAuthoritative() && m_NetworkAnimator.IsOwner))
                        {
                            // Flush any pending messages
                            FlushMessages();
                        }

                        // Everyone applies any parameters updated
                        if (m_ProcessParameterUpdates.Count > 0)
                        {
                            for (int i = 0; i < m_ProcessParameterUpdates.Count; i++)
                            {
                                var parameterUpdate = m_ProcessParameterUpdates[i];
                                m_NetworkAnimator.UpdateParameters(ref parameterUpdate);
                            }
                            m_ProcessParameterUpdates.Clear();
                        }

                        // Only the authority checks for Animator changes
                        if (hasAuthority)
                        {
                            m_NetworkAnimator.CheckForAnimatorChanges();
                        }
                        break;
                    }
            }
        }

        /// <summary>
        /// A pending outgoing Animation update for (n) clients
        /// </summary>
        private struct AnimationUpdate
        {
            public RpcParams RpcParams;
            public NetworkAnimator.AnimationMessage AnimationMessage;
        }

        private readonly List<AnimationUpdate> m_SendAnimationUpdates = new List<AnimationUpdate>();

        /// <summary>
        /// Invoked when a server needs to forwarding an update to the animation state
        /// </summary>
        internal void SendAnimationUpdate(NetworkAnimator.AnimationMessage animationMessage, RpcParams rpcParams = default)
        {
            m_SendAnimationUpdates.Add(new AnimationUpdate { RpcParams = rpcParams, AnimationMessage = animationMessage });
        }

        private struct ParameterUpdate
        {
            public RpcParams RpcParams;
            public NetworkAnimator.ParametersUpdateMessage ParametersUpdateMessage;
        }

        private readonly List<ParameterUpdate> m_SendParameterUpdates = new List<ParameterUpdate>();

        /// <summary>
        /// Invoked when a server needs to forwarding an update to the parameter state
        /// </summary>
        internal void SendParameterUpdate(NetworkAnimator.ParametersUpdateMessage parametersUpdateMessage, RpcParams rpcParams = default)
        {
            m_SendParameterUpdates.Add(new ParameterUpdate { RpcParams = rpcParams, ParametersUpdateMessage = parametersUpdateMessage });
        }

        private readonly List<NetworkAnimator.ParametersUpdateMessage> m_ProcessParameterUpdates = new List<NetworkAnimator.ParametersUpdateMessage>();
        internal void ProcessParameterUpdate(NetworkAnimator.ParametersUpdateMessage parametersUpdateMessage)
        {
            m_ProcessParameterUpdates.Add(parametersUpdateMessage);
        }

        private struct TriggerUpdate
        {
            public bool SendToServer;
            public RpcParams RpcParams;
            public NetworkAnimator.AnimationTriggerMessage AnimationTriggerMessage;
        }

        private readonly List<TriggerUpdate> m_SendTriggerUpdates = new List<TriggerUpdate>();

        /// <summary>
        /// Invoked when a server needs to forward an update to a Trigger state
        /// </summary>
        internal void QueueTriggerUpdateToClient(NetworkAnimator.AnimationTriggerMessage animationTriggerMessage, RpcParams clientRpcParams = default)
        {
            m_SendTriggerUpdates.Add(new TriggerUpdate { RpcParams = clientRpcParams, AnimationTriggerMessage = animationTriggerMessage });
        }

        internal void QueueTriggerUpdateToServer(NetworkAnimator.AnimationTriggerMessage animationTriggerMessage)
        {
            m_SendTriggerUpdates.Add(new TriggerUpdate { AnimationTriggerMessage = animationTriggerMessage, SendToServer = true });
        }

        internal void DeregisterUpdate()
        {
            this.UnregisterNetworkUpdate(NetworkUpdateStage.PreUpdate);
        }

        internal NetworkAnimatorStateChangeHandler(NetworkAnimator networkAnimator)
        {
            m_NetworkAnimator = networkAnimator;
            m_IsServer = networkAnimator.LocalNetworkManager.IsServer;
            this.RegisterNetworkUpdate(NetworkUpdateStage.PreUpdate);
        }
    }

    /// <summary>
    /// NetworkAnimator enables remote synchronization of <see cref="UnityEngine.Animator"/> state for on network objects.
    /// </summary>
    [AddComponentMenu("Netcode/Network Animator")]
    [HelpURL(HelpUrls.NetworkAnimator)]
    public partial class NetworkAnimator : NetworkBehaviour, ISerializationCallbackReceiver
    {
#if UNITY_EDITOR
        [HideInInspector]
        [SerializeField]
        internal bool NetworkAnimatorExpanded;
#endif

        [Serializable]
        internal class TransitionStateInfo
        {
            public bool IsCrossFadeExit;
            public int Layer;
            public int OriginatingState;
            public int DestinationState;
            public float TransitionDuration;
            public int TriggerNameHash;
            public int TransitionIndex;
        }

        /// <summary>
        /// Determines if the server or client owner pushes animation state updates.
        /// </summary>
        public enum AuthorityModes
        {
            /// <summary>
            /// Server pushes animator state updates.
            /// </summary>
            Server,
            /// <summary>
            /// Client owner pushes animator state updates.
            /// </summary>
            Owner,
        }

        /// <summary>
        /// Determines whether this <see cref="NetworkAnimator"/> instance will have state updates pushed by the server or the client owner.
        /// <see cref="AuthorityModes"/>
        /// </summary>
#if MULTIPLAYER_SERVICES_SDK_INSTALLED
        [Tooltip("Selects who has authority(sends state updates) over the<see cref=\"NetworkAnimator\"/> instance.When the network topology is set to distributed authority, this always defaults to owner authority.If server (the default), then only server-side adjustments to the " +
            "<see cref=\"NetworkAnimator\"> instance will be synchronized with clients. If owner (or client), then only the owner-side adjustments to the <see cref=\"NetworkAnimator\"/> instance will be synchronized with both the server and other clients.")]
#else
        [Tooltip("Selects who has authority (sends state updates) over the <see cref=\"NetworkAnimator\"/> instance. If server (the default), then only server-side adjustments to the <see cref=\"NetworkAnimator\"/> instance will be synchronized with clients. If owner (or client), " +
            "then only the owner-side adjustments to the <see cref=\"NetworkAnimator\"/> instance will be synchronized with both the server and other clients.")]
#endif
        public AuthorityModes AuthorityMode;

        [Tooltip("The animator that this NetworkAnimator component will be synchronizing.")]
        [SerializeField] private Animator m_Animator;

        /// <summary>
        /// The <see cref="Animator"/> associated with this <see cref="NetworkAnimator"/> instance.
        /// </summary>
        public Animator Animator
        {
            get => m_Animator;
            set => m_Animator = value;
        }

        /// <summary>
        /// Used to build the destination state to transition info table
        /// </summary>
        [HideInInspector]
        [SerializeField]
        internal List<TransitionStateInfo> TransitionStateInfoList;

        // Used to get the associated transition information required to synchronize late joining clients with transitions
        // [Layer][DestinationState][TransitionStateInfo per originating state]
        private readonly Dictionary<int, Dictionary<int, List<TransitionStateInfo>>> m_DestinationStateToTransitionInfo = new Dictionary<int, Dictionary<int, List<TransitionStateInfo>>>();

        // Named differently to avoid serialization conflicts with NetworkBehaviour
        internal NetworkManager LocalNetworkManager;

        internal bool DistributedAuthorityMode;

        /// <summary>
        /// Builds the <see cref="m_DestinationStateToTransitionInfo"/> lookup table
        /// </summary>
        private void BuildDestinationToTransitionInfoTable()
        {
            m_DestinationStateToTransitionInfo.Clear();
            foreach (var entry in TransitionStateInfoList)
            {
                m_DestinationStateToTransitionInfo.TryAdd(entry.Layer, new Dictionary<int, List<TransitionStateInfo>>());
                var destinationStateTransitionInfo = m_DestinationStateToTransitionInfo[entry.Layer];
                if (!destinationStateTransitionInfo.TryGetValue(entry.DestinationState, out var transitions))
                {
                    transitions = new List<TransitionStateInfo>();
                    destinationStateTransitionInfo.Add(entry.DestinationState, transitions);
                }
                transitions.Add(entry);
            }
        }

        /// <summary>
        /// Gets the transition info for a destination state, matched by originating state since several states can
        /// transition into the same destination. Transitions not in the table, such as non-trigger ones, return false.
        /// </summary>
        internal bool TryGetTransitionInfo(int layer, int destinationState, int originatingState, out TransitionStateInfo transitionInfo)
        {
            transitionInfo = null;
            if (!m_DestinationStateToTransitionInfo.TryGetValue(layer, out var layerTransitions) || !layerTransitions.TryGetValue(destinationState, out var transitions))
            {
                return false;
            }

            foreach (var entry in transitions)
            {
                if (entry.OriginatingState == originatingState)
                {
                    transitionInfo = entry;
                    return true;
                }
            }
            return false;
        }

        [Serializable]
        internal class AnimatorParameterEntry
        {
#pragma warning disable IDE1006
            [HideInInspector]
            public string name;
#pragma warning restore IDE1006
            public int NameHash;
            public bool Synchronize;
            public AnimatorControllerParameterType ParameterType;
        }

        [Serializable]
        internal class AnimatorParametersListContainer
        {
            public List<AnimatorParameterEntry> ParameterEntries = new List<AnimatorParameterEntry>();
        }

        [SerializeField]
        internal AnimatorParametersListContainer AnimatorParameterEntries;

        private readonly Dictionary<int, AnimatorParameterEntry> m_AnimatorParameterEntryTable = new Dictionary<int, AnimatorParameterEntry>();

#if UNITY_EDITOR
        [HideInInspector]
        [SerializeField]
        internal bool AnimatorParametersExpanded;

        private readonly Dictionary<int, AnimatorControllerParameter> m_ParameterToNameLookup = new Dictionary<int, AnimatorControllerParameter>();

        private void AddTransitionStateInfo(int layerIndex, AnimatorState originatingState, AnimatorState destinationState, AnimatorStateTransition transition, AnimatorControllerParameter parameter, int transitionIndex)
        {
            var transitionInfo = new TransitionStateInfo()
            {
                Layer = layerIndex,
                OriginatingState = originatingState.nameHash,
                DestinationState = destinationState.nameHash,
                TransitionDuration = transition.duration,
                TriggerNameHash = parameter.nameHash,
                TransitionIndex = transitionIndex
            };
            TransitionStateInfoList.Add(transitionInfo);
        }

        private void AddStateMachineDestinations(int layerIndex, AnimatorState originatingState, AnimatorStateMachine destinationStateMachine, AnimatorStateTransition transition,
            AnimatorControllerParameter parameter, int transitionIndex, HashSet<AnimatorStateMachine> visitedStateMachines)
        {
            if (!visitedStateMachines.Add(destinationStateMachine))
            {
                return;
            }

            if (destinationStateMachine.defaultState != null)
            {
                AddTransitionStateInfo(layerIndex, originatingState, destinationStateMachine.defaultState, transition, parameter, transitionIndex);
            }

            foreach (var entryTransition in destinationStateMachine.entryTransitions)
            {
                if (entryTransition.destinationState != null)
                {
                    AddTransitionStateInfo(layerIndex, originatingState, entryTransition.destinationState, transition, parameter, transitionIndex);
                }
                else if (entryTransition.destinationStateMachine != null)
                {
                    AddStateMachineDestinations(layerIndex, originatingState, entryTransition.destinationStateMachine, transition, parameter, transitionIndex, visitedStateMachines);
                }
            }
        }

        private void AddExitTransitionStateInfo(int layerIndex, AnimatorState originatingState, AnimatorStateMachine exitingStateMachine, AnimatorStateTransition transition,
            AnimatorControllerParameter parameter, int transitionIndex, List<AnimatorStateMachine> parentStateMachines, int parentIndex)
        {
            // Exiting the layer's root state machine re-enters it through its Entry node
            if (parentIndex < 0)
            {
                AddStateMachineDestinations(layerIndex, originatingState, exitingStateMachine, transition, parameter, transitionIndex, new HashSet<AnimatorStateMachine>());
                return;
            }

            var parentStateMachine = parentStateMachines[parentIndex];
            var stateMachineTransitions = parentStateMachine.GetStateMachineTransitions(exitingStateMachine);
            // With no transition out of the sub-state machine, its Exit goes through the parent's Entry node
            if (stateMachineTransitions.Length == 0)
            {
                AddStateMachineDestinations(layerIndex, originatingState, parentStateMachine, transition, parameter, transitionIndex, new HashSet<AnimatorStateMachine>());
                return;
            }

            foreach (var stateMachineTransition in stateMachineTransitions)
            {
                if (stateMachineTransition.destinationState != null)
                {
                    AddTransitionStateInfo(layerIndex, originatingState, stateMachineTransition.destinationState, transition, parameter, transitionIndex);
                }
                else if (stateMachineTransition.destinationStateMachine != null)
                {
                    AddStateMachineDestinations(layerIndex, originatingState, stateMachineTransition.destinationStateMachine, transition, parameter, transitionIndex, new HashSet<AnimatorStateMachine>());
                }
                else if (stateMachineTransition.isExit)
                {
                    AddExitTransitionStateInfo(layerIndex, originatingState, parentStateMachine, transition, parameter, transitionIndex, parentStateMachines, parentIndex - 1);
                }
            }
        }

        private void ParseStateMachineStates(int layerIndex, ref AnimatorController animatorController, ref AnimatorStateMachine stateMachine, List<AnimatorStateMachine> parentStateMachines = null)
        {
            for (int y = 0; y < stateMachine.states.Length; y++)
            {
                var animatorState = stateMachine.states[y].state;
                for (int z = 0; z < animatorState.transitions.Length; z++)
                {
                    var transition = animatorState.transitions[z];
                    if (transition.conditions.Length == 0 && transition.isExit)
                    {
                        // We don't need to worry about exit transitions with no conditions
                        continue;
                    }

                    foreach (var condition in transition.conditions)
                    {
                        var parameterName = condition.parameter;

                        var parameters = animatorController.parameters;
                        // Find the associated parameter for the condition
                        foreach (var parameter in parameters)
                        {
                            // Only process the associated parameter(s)
                            if (parameter.name != parameterName)
                            {
                                continue;
                            }

                            switch (parameter.type)
                            {
                                case AnimatorControllerParameterType.Trigger:
                                    {
                                        if (transition.destinationState != null)
                                        {
                                            AddTransitionStateInfo(layerIndex, animatorState, transition.destinationState, transition, parameter, z);
                                        }
                                        else if (transition.isExit)
                                        {
                                            AddExitTransitionStateInfo(layerIndex, animatorState, stateMachine, transition, parameter, z, parentStateMachines, parentStateMachines != null ? parentStateMachines.Count - 1 : -1);
                                        }
                                        else if (transition.destinationStateMachine != null)
                                        {
                                            AddStateMachineDestinations(layerIndex, animatorState, transition.destinationStateMachine, transition, parameter, z, new HashSet<AnimatorStateMachine>());
                                        }
                                        else
                                        {
                                            Debug.LogError($"[{name}][Conditional Transition for {animatorState.name}] Conditional triggered transition has neither a DestinationState nor a DestinationStateMachine! This transition is not likely to synchronize properly. " +
                                                $"Please file a GitHub issue about this error with details about your Animator's setup.");
                                        }
                                        break;
                                    }
                                default:
                                    break;
                            }
                        }
                    }
                }
            }

            var childStateMachineParents = parentStateMachines != null ? new List<AnimatorStateMachine>(parentStateMachines) : new List<AnimatorStateMachine>();
            childStateMachineParents.Add(stateMachine);
            foreach (var childStateMachine in stateMachine.stateMachines)
            {
                var nestedStateMachine = childStateMachine.stateMachine;
                // A missing sub-state machine asset reference leaves this null
                if (nestedStateMachine != null)
                {
                    ParseStateMachineStates(layerIndex, ref animatorController, ref nestedStateMachine, childStateMachineParents);
                }
            }
        }

        /// <summary>
        /// Creates the TransitionStateInfoList table
        /// </summary>
        private void BuildTransitionStateInfoList()
        {
            if (m_Animator == null)
            {
                return;
            }

            TransitionStateInfoList = new List<TransitionStateInfo>();
            var animControllerType = m_Animator.runtimeAnimatorController.GetType();
            var animatorController = (AnimatorController)null;

            if (animControllerType == typeof(AnimatorOverrideController))
            {
                animatorController = ((AnimatorOverrideController)m_Animator.runtimeAnimatorController).runtimeAnimatorController as AnimatorController;
            }
            else if (animControllerType == typeof(AnimatorController))
            {
                animatorController = m_Animator.runtimeAnimatorController as AnimatorController;
            }

            if (animatorController == null)
            {
                return;
            }

            for (int x = 0; x < animatorController.layers.Length; x++)
            {
                var stateMachine = animatorController.layers[x].stateMachine;
                ParseStateMachineStates(x, ref animatorController, ref stateMachine);
            }
        }

        private void ProcessParameterEntries()
        {
            if (!Animator)
            {
                if (AnimatorParameterEntries != null && AnimatorParameterEntries.ParameterEntries.Count > 0)
                {
                    AnimatorParameterEntries.ParameterEntries.Clear();
                }
                return;
            }

            var animControllerType = m_Animator.runtimeAnimatorController.GetType();
            var animatorController = (AnimatorController)null;

            if (animControllerType == typeof(AnimatorOverrideController))
            {
                animatorController = ((AnimatorOverrideController)m_Animator.runtimeAnimatorController).runtimeAnimatorController as AnimatorController;
            }
            else if (animControllerType == typeof(AnimatorController))
            {
                animatorController = m_Animator.runtimeAnimatorController as AnimatorController;
            }
            if (animatorController == null)
            {
                return;
            }
            var parameters = animatorController.parameters;

            var parametersToRemove = new List<AnimatorParameterEntry>();
            m_ParameterToNameLookup.Clear();
            foreach (var parameter in parameters)
            {
                m_ParameterToNameLookup.Add(parameter.nameHash, parameter);
            }

            // Rebuild the parameter entry table for the inspector view
            m_AnimatorParameterEntryTable.Clear();
            foreach (var parameterEntry in AnimatorParameterEntries.ParameterEntries)
            {
                // Check for removed parameters.
                if (!m_ParameterToNameLookup.ContainsKey(parameterEntry.NameHash))
                {
                    parametersToRemove.Add(parameterEntry);
                    // Skip this removed entry
                    continue;
                }

                // Build the list of known parameters
                m_AnimatorParameterEntryTable.TryAdd(parameterEntry.NameHash, parameterEntry);

                var parameter = m_ParameterToNameLookup[parameterEntry.NameHash];
                parameterEntry.name = parameter.name;
                parameterEntry.ParameterType = parameter.type;
            }

            // Update for removed parameters
            foreach (var parameterEntry in parametersToRemove)
            {
                AnimatorParameterEntries.ParameterEntries.Remove(parameterEntry);
            }

            // Update any newly added parameters
            foreach (var parameterLookUp in m_ParameterToNameLookup)
            {
                if (!m_AnimatorParameterEntryTable.ContainsKey(parameterLookUp.Value.nameHash))
                {
                    var animatorParameterEntry = new AnimatorParameterEntry()
                    {
                        name = parameterLookUp.Value.name,
                        NameHash = parameterLookUp.Value.nameHash,
                        ParameterType = parameterLookUp.Value.type,
                        Synchronize = true,
                    };
                    AnimatorParameterEntries.ParameterEntries.Add(animatorParameterEntry);
                    m_AnimatorParameterEntryTable.Add(parameterLookUp.Value.nameHash, animatorParameterEntry);
                }
            }
        }

        /// <summary>
        /// In-Editor Only
        /// Virtual OnValidate method for custom derived NetworkAnimator classes.
        /// </summary>
        protected virtual void OnValidate()
        {
            BuildTransitionStateInfoList();
            ProcessParameterEntries();
        }
#endif

        public void OnAfterDeserialize()
        {
            BuildDestinationToTransitionInfoTable();
        }

        public void OnBeforeSerialize()
        {
            // Do nothing when serializing (handled during OnValidate)
        }

        internal struct AnimationState : INetworkSerializable
        {
            // Not to be serialized, used for processing the animation state
            internal bool HasBeenProcessed;
            internal int StateHash;
            internal float NormalizedTime;
            internal int Layer;
            internal float Weight;
            internal float Duration;

            // For synchronizing transitions
            internal bool Transition;
            internal bool CrossFade;

            // Flags for bool states
            private const byte k_IsTransition = 0x01;
            private const byte k_IsCrossFade = 0x02;

            // Used to serialize the bool states
            private byte m_StateFlags;

            // The StateHash is where the transition starts
            // and the DestinationStateHash is the destination state
            internal int DestinationStateHash;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                if (serializer.IsWriter)
                {
                    var writer = serializer.GetFastBufferWriter();
                    m_StateFlags = 0x00;
                    if (Transition)
                    {
                        m_StateFlags |= k_IsTransition;
                    }
                    if (CrossFade)
                    {
                        m_StateFlags |= k_IsCrossFade;
                    }
                    serializer.SerializeValue(ref m_StateFlags);

                    BytePacker.WriteValuePacked(writer, StateHash);
                    BytePacker.WriteValuePacked(writer, Layer);
                    if (Transition)
                    {
                        BytePacker.WriteValuePacked(writer, DestinationStateHash);
                    }
                }
                else
                {
                    var reader = serializer.GetFastBufferReader();
                    serializer.SerializeValue(ref m_StateFlags);
                    Transition = (m_StateFlags & k_IsTransition) == k_IsTransition;
                    CrossFade = (m_StateFlags & k_IsCrossFade) == k_IsCrossFade;

                    ByteUnpacker.ReadValuePacked(reader, out StateHash);
                    ByteUnpacker.ReadValuePacked(reader, out Layer);
                    if (Transition)
                    {
                        ByteUnpacker.ReadValuePacked(reader, out DestinationStateHash);
                    }
                }

                serializer.SerializeValue(ref NormalizedTime);
                serializer.SerializeValue(ref Weight);

                // Cross-fading includes the duration of the cross-fade.
                if (CrossFade)
                {
                    serializer.SerializeValue(ref Duration);
                }
            }
        }

        internal struct AnimationMessage : INetworkSerializable
        {
            // Not to be serialized, used for processing the animation message
            internal bool HasBeenProcessed;

            // This is preallocated/populated in OnNetworkSpawn for all instances in the event ownership or
            // authority changes. When serializing, IsDirtyCount determines how many AnimationState entries
            // should be serialized from the list. When deserializing the list is created and populated with
            // only the number of AnimationStates received which is dictated by the deserialized IsDirtyCount.
            internal List<AnimationState> AnimationStates;

            // Used to determine how many AnimationState entries we are sending or receiving
            internal int IsDirtyCount;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                var animationState = new AnimationState();
                if (serializer.IsReader)
                {
                    AnimationStates = new List<AnimationState>();

                    serializer.SerializeValue(ref IsDirtyCount);
                    // Since we create a new AnimationMessage when deserializing
                    // we need to create new animation states for each incoming
                    // AnimationState being updated
                    for (int i = 0; i < IsDirtyCount; i++)
                    {
                        animationState = new AnimationState();
                        serializer.SerializeValue(ref animationState);
                        AnimationStates.Add(animationState);
                    }
                }
                else
                {
                    // When writing, only send the counted dirty animation states
                    serializer.SerializeValue(ref IsDirtyCount);
                    for (int i = 0; i < IsDirtyCount; i++)
                    {
                        animationState = AnimationStates[i];
                        serializer.SerializeNetworkSerializable(ref animationState);
                    }
                }
            }
        }

        internal struct ParametersUpdateMessage : INetworkSerializable
        {
            internal byte[] Parameters;
            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Parameters);
            }
        }

        internal struct AnimationTriggerMessage : INetworkSerializable
        {
            internal int Hash;
            internal bool IsTriggerSet;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Hash);
                serializer.SerializeValue(ref IsTriggerSet);
            }
        }

        /// <summary>
        /// Determines whether the <see cref="NetworkAnimator"/> is <see cref="AuthorityModes.Server"/> or <see cref="AuthorityModes.Owner"/> based on the <see cref="AuthorityMode"/> field.
        /// Optionally, you can still derive from <see cref="NetworkAnimator"/> and override the <see cref="OnIsServerAuthoritative"/> method.
        /// </summary>
        /// <returns>True if this <see cref="NetworkAnimator"/> is server authoritative, false otherwise</returns>
        public bool IsServerAuthoritative()
        {
            return OnIsServerAuthoritative();
        }

        /// <summary>
        /// Override this method and return false to switch to owner authoritative mode.<br />
        /// Alternately, you can update the <see cref="AuthorityMode"/> field within the inspector view to select the authority mode.
        /// </summary>
        /// <remarks>
        /// When using a distributed authority network topology, this will default to
        /// owner authoritative.
        /// </remarks>
        protected virtual bool OnIsServerAuthoritative()
        {
            if (DistributedAuthorityMode)
            {
                return false;
            }
            return AuthorityMode == AuthorityModes.Server;
        }

        private int[] m_TransitionHash;
        private int[] m_AnimationHash;
        private float[] m_LayerWeights;
        private List<int> m_ParametersToUpdate;
        private RpcParams m_RpcParams;
        private IGroupRpcTarget m_TargetGroup;
        private AnimationMessage m_AnimationMessage;
        private NetworkAnimatorStateChangeHandler m_NetworkAnimatorStateChangeHandler;

        /// <summary>
        /// Used for integration test purposes
        /// </summary>
        internal List<AnimatorStateInfo> SynchronizationStateInfo;

        private unsafe struct AnimatorParamCache
        {
            internal bool Exclude;
            internal int Hash;
            internal int Type;
            internal fixed byte Value[4]; // this is a max size of 4 bytes
        }

        // 128 bytes per Animator
        private FastBufferWriter m_ParameterWriter;

        private NativeArray<AnimatorParamCache> m_CachedAnimatorParameters;

        // We cache these values because UnsafeUtility.EnumToInt uses direct IL that allows a non-boxing conversion
        private struct AnimationParamEnumWrapper
        {
            internal static readonly int AnimatorControllerParameterInt;
            internal static readonly int AnimatorControllerParameterFloat;
            internal static readonly int AnimatorControllerParameterBool;
            internal static readonly int AnimatorControllerParameterTriggerBool;

            static AnimationParamEnumWrapper()
            {
                AnimatorControllerParameterInt = UnsafeUtility.EnumToInt(AnimatorControllerParameterType.Int);
                AnimatorControllerParameterFloat = UnsafeUtility.EnumToInt(AnimatorControllerParameterType.Float);
                AnimatorControllerParameterBool = UnsafeUtility.EnumToInt(AnimatorControllerParameterType.Bool);
                AnimatorControllerParameterTriggerBool = UnsafeUtility.EnumToInt(AnimatorControllerParameterType.Trigger);
            }
        }

        /// <summary>
        /// Only things instantiated/created within OnNetworkSpawn should be
        /// cleaned up here.
        /// </summary>
        private void SpawnCleanup()
        {
            m_NetworkAnimatorStateChangeHandler?.DeregisterUpdate();
            m_NetworkAnimatorStateChangeHandler = null;
        }

        public override void OnDestroy()
        {
            SpawnCleanup();

            m_TargetGroup?.Target?.Dispose();

            if (m_CachedAnimatorParameters != null && m_CachedAnimatorParameters.IsCreated)
            {
                m_CachedAnimatorParameters.Dispose();
            }

            if (m_ParameterWriter.IsInitialized)
            {
                m_ParameterWriter.Dispose();
            }
            base.OnDestroy();
        }

        protected virtual void Awake()
        {
            if (!m_Animator)
            {
#if !UNITY_EDITOR
                Debug.LogWarning($"{nameof(NetworkAnimator)} {name} does not have an {nameof(UnityEngine.Animator)} assigned to it. The {nameof(NetworkAnimator)} will not initialize properly.");
#endif
                return;
            }

            foreach (var parameterEntry in AnimatorParameterEntries.ParameterEntries)
            {
                m_AnimatorParameterEntryTable.TryAdd(parameterEntry.NameHash, parameterEntry);
            }

            int layers = m_Animator.layerCount;
            // Initializing the below arrays for everyone handles an issue
            // when running in owner authoritative mode and the owner changes.
            m_TransitionHash = new int[layers];
            m_AnimationHash = new int[layers];
            m_LayerWeights = new float[layers];

            // We initialize the m_AnimationMessage for all instances in the event that
            // ownership or authority changes during runtime.
            m_AnimationMessage = new AnimationMessage
            {
                AnimationStates = new List<AnimationState>()
            };

            // Store off our current layer weights and create our animation
            // state entries per layer.
            for (int layer = 0; layer < m_Animator.layerCount; layer++)
            {
                // We create an AnimationState per layer to preallocate the maximum
                // number of possible AnimationState changes we could send in one
                // AnimationMessage.
                m_AnimationMessage.AnimationStates.Add(new AnimationState());
                float layerWeightNow = m_Animator.GetLayerWeight(layer);
                m_LayerWeights[layer] = layerWeightNow;
            }

            // The total initialization size calculated for the m_ParameterWriter write buffer.
            var totalParameterSize = sizeof(uint);

            // Build our reference parameter values to detect when they change
            var parameters = m_Animator.parameters;
            m_CachedAnimatorParameters = new NativeArray<AnimatorParamCache>(parameters.Length, Allocator.Persistent);
            m_ParametersToUpdate = new List<int>(parameters.Length);

            // Include all parameters including any controlled by an AnimationCurve as this could change during runtime.
            // We ignore changes to any parameter controlled by an AnimationCurve when we are checking for changes in
            // the Animator's parameters.
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                var synchronizeParameter = true;
                if (m_AnimatorParameterEntryTable.TryGetValue(parameter.nameHash, out var entry))
                {
                    synchronizeParameter = entry.Synchronize;
                }

                var cacheParam = new AnimatorParamCache
                {
                    Type = UnsafeUtility.EnumToInt(parameter.type),
                    Hash = parameter.nameHash,
                    Exclude = !synchronizeParameter
                };

                unsafe
                {
                    switch (parameter.type)
                    {
                        case AnimatorControllerParameterType.Float:
                            var value = m_Animator.GetFloat(cacheParam.Hash);
                            UnsafeUtility.WriteArrayElement(cacheParam.Value, 0, value);
                            break;
                        case AnimatorControllerParameterType.Int:
                            var valueInt = m_Animator.GetInteger(cacheParam.Hash);
                            UnsafeUtility.WriteArrayElement(cacheParam.Value, 0, valueInt);
                            break;
                        case AnimatorControllerParameterType.Bool:
                            var valueBool = m_Animator.GetBool(cacheParam.Hash);
                            UnsafeUtility.WriteArrayElement(cacheParam.Value, 0, valueBool);
                            break;
                    }
                }

                m_CachedAnimatorParameters[i] = cacheParam;

                // Calculate parameter sizes (index + type size)
                switch (parameter.type)
                {
                    case AnimatorControllerParameterType.Int:
                        {
                            totalParameterSize += sizeof(int) * 2;
                            break;
                        }
                    case AnimatorControllerParameterType.Bool:
                    case AnimatorControllerParameterType.Trigger:
                        {
                            // Bool is serialized to 1 byte
                            totalParameterSize += sizeof(int) + 1;
                            break;
                        }
                    case AnimatorControllerParameterType.Float:
                        {
                            totalParameterSize += sizeof(int) + sizeof(float);
                            break;
                        }
                }
            }

            if (m_ParameterWriter.IsInitialized)
            {
                m_ParameterWriter.Dispose();
            }

            // Create our parameter write buffer for serialization
            m_ParameterWriter = new FastBufferWriter(totalParameterSize, Allocator.Persistent);
        }

        /// <summary>
        /// Used for integration test to validate that the
        /// AnimationMessage.AnimationStates remains the same
        /// size as the layer count.
        /// </summary>
        internal AnimationMessage GetAnimationMessage()
        {
            return m_AnimationMessage;
        }

        internal override void InternalOnNetworkPreSpawn(ref NetworkManager networkManager)
        {
            // Save internal state references
            LocalNetworkManager = networkManager;
            DistributedAuthorityMode = LocalNetworkManager.DistributedAuthorityMode;
        }

        /// <inheritdoc/>
        public override void OnNetworkSpawn()
        {
            // If there is no assigned Animator then generate a server network warning (logged locally and if applicable on the server-host side as well).
            if (m_Animator == null)
            {
                NetworkLog.LogWarningServer($"[{gameObject.name}][{nameof(NetworkAnimator)}] {nameof(Animator)} is not assigned! Animation synchronization will not work for this instance!");
            }

            m_TargetGroup = RpcTarget.Group(new List<ulong>(128), RpcTargetUse.Persistent) as IGroupRpcTarget;
            m_RpcParams = new RpcParams()
            {
                Send = new RpcSendParams()
                {
                    Target = m_TargetGroup?.Target
                }
            };

            // Create a handler for state changes
            m_NetworkAnimatorStateChangeHandler = new NetworkAnimatorStateChangeHandler(this);
        }

        /// <inheritdoc/>
        public override void OnNetworkDespawn()
        {
            SpawnCleanup();
        }

        /// <summary>
        /// Writes all parameter and state information needed to initially synchronize a client
        /// </summary>
        private void WriteSynchronizationData<T>(ref BufferSerializer<T> serializer) where T : IReaderWriter
        {
            // Parameter synchronization
            {
                // We include all parameters for the initial synchronization
                m_ParametersToUpdate.Clear();
                for (int i = 0; i < m_CachedAnimatorParameters.Length; i++)
                {
                    if (m_CachedAnimatorParameters[i].Exclude)
                    {
                        continue;
                    }
                    m_ParametersToUpdate.Add(i);
                }
                // Write, apply, and serialize
                WriteParameters(ref m_ParameterWriter);
                var parametersMessage = new ParametersUpdateMessage
                {
                    Parameters = m_ParameterWriter.ToArray()
                };
                serializer.SerializeValue(ref parametersMessage);
            }

            // Animation state synchronization
            {
                // Reset the dirty count before synchronizing the newly connected client with all layers
                m_AnimationMessage.IsDirtyCount = 0;

                for (int layer = 0; layer < m_Animator.layerCount; layer++)
                {
                    var synchronizationStateInfo = m_Animator.GetCurrentAnimatorStateInfo(layer);
                    SynchronizationStateInfo?.Add(synchronizationStateInfo);
                    var stateHash = synchronizationStateInfo.fullPathHash;
                    var normalizedTime = synchronizationStateInfo.normalizedTime;
                    var isInTransition = m_Animator.IsInTransition(layer);

                    // Grab one of the available AnimationState entries, so we can fill it with the current
                    // layer's animation state.
                    var animationState = m_AnimationMessage.AnimationStates[layer];

                    // Synchronizing transitions with trigger conditions for late joining clients is now
                    // handled by cross-fading between the late joining client's current layer's AnimationState
                    // and the transition's destination AnimationState.
                    if (isInTransition)
                    {
                        var tt = m_Animator.GetAnimatorTransitionInfo(layer);
                        var nextState = m_Animator.GetNextAnimatorStateInfo(layer);

                        if (nextState.length > 0)
                        {
                            var nextStateTotalSpeed = nextState.speed * nextState.speedMultiplier;
                            var nextStateAdjustedLength = nextState.length * nextStateTotalSpeed;
                            // TODO: We need to get the transition curve for the target state as well as some
                            // reasonable RTT estimate in order to get a more precise normalized synchronization time
                            var transitionTime = Mathf.Min(tt.duration, tt.duration * tt.normalizedTime) * 0.5f;
                            normalizedTime = Mathf.Min(1.0f, transitionTime > 0.0f ? transitionTime / nextStateAdjustedLength : 0.0f);
                        }
                        else
                        {
                            normalizedTime = 0.0f;
                        }
                        stateHash = nextState.fullPathHash;

                        // Check if this transition can be synchronized using cross-fading
                        if (TryGetTransitionInfo(layer, nextState.shortNameHash, synchronizationStateInfo.shortNameHash, out var transitionInfo))
                        {
                            stateHash = transitionInfo.OriginatingState;
                            // Set the destination state to cross-fade to from the originating state
                            animationState.DestinationStateHash = transitionInfo.DestinationState;
                        }
                    }

                    // The only time this could be set to true
                    animationState.Transition = isInTransition;
                    // When a transition, this is the originating/starting state
                    animationState.StateHash = stateHash;
                    animationState.NormalizedTime = normalizedTime;
                    animationState.Layer = layer;
                    animationState.Weight = m_LayerWeights[layer];

                    // Apply the changes
                    m_AnimationMessage.AnimationStates[layer] = animationState;
                }
                // Send all animation states
                m_AnimationMessage.IsDirtyCount = m_Animator.layerCount;
                m_AnimationMessage.NetworkSerialize(serializer);
            }
        }

        /// <summary>
        /// Used to synchronize newly joined clients
        /// </summary>
        protected override void OnSynchronize<T>(ref BufferSerializer<T> serializer)
        {
            if (serializer.IsWriter)
            {
                WriteSynchronizationData(ref serializer);
            }
            else
            {
                var parameters = new ParametersUpdateMessage();
                var animationMessage = new AnimationMessage();
                serializer.SerializeValue(ref parameters);
                UpdateParameters(ref parameters);
                serializer.SerializeValue(ref animationMessage);
                foreach (var animationState in animationMessage.AnimationStates)
                {
                    UpdateAnimationState(animationState);
                }
            }
        }

        /// <summary>
        /// Checks for animation state changes in:
        /// -Layer weights
        /// -Cross-fades
        /// -Transitions
        /// -Layer AnimationStates
        /// </summary>
        private void CheckForStateChange(int layer)
        {
            var stateChangeDetected = false;
            var animState = m_AnimationMessage.AnimationStates[m_AnimationMessage.IsDirtyCount];
            float layerWeightNow = m_Animator.GetLayerWeight(layer);
            animState.CrossFade = false;
            animState.Transition = false;
            animState.NormalizedTime = 0.0f;
            animState.Layer = layer;
            animState.Duration = 0.0f;
            animState.Weight = m_LayerWeights[layer];
            animState.DestinationStateHash = 0;

            if (layerWeightNow != m_LayerWeights[layer])
            {
                m_LayerWeights[layer] = layerWeightNow;
                stateChangeDetected = true;
                animState.Weight = layerWeightNow;
            }

            AnimatorStateInfo st = m_Animator.GetCurrentAnimatorStateInfo(layer);

            if (m_Animator.IsInTransition(layer))
            {
                AnimatorTransitionInfo tt = m_Animator.GetAnimatorTransitionInfo(layer);
                AnimatorStateInfo nt = m_Animator.GetNextAnimatorStateInfo(layer);
                if (tt.anyState && tt.fullPathHash == 0 && m_TransitionHash[layer] != nt.fullPathHash)
                {
                    m_TransitionHash[layer] = nt.fullPathHash;
                    m_AnimationHash[layer] = 0;
                    // Next state is the destination state for cross-fade
                    animState.DestinationStateHash = nt.fullPathHash;
                    animState.CrossFade = true;
                    animState.Transition = true;
                    animState.Duration = tt.duration;
                    animState.NormalizedTime = tt.normalizedTime;
                    stateChangeDetected = true;
                    //Debug.Log($"[Cross-Fade] To-Hash: {nt.fullPathHash} | TI-Duration: ({tt.duration}) | TI-Norm: ({tt.normalizedTime}) | From-Hash: ({m_AnimationHash[layer]}) | SI-FPHash: ({st.fullPathHash}) | SI-Norm: ({st.normalizedTime})");
                }
                // Handle as a non-cross-fade transition when:
                // - not an "any state" transition and this is a new transition on this layer
                // - the layer is either absent from the lookup table (cross-layer transition) or its destination state is present
                // Skipping this block means we are in a "dual trigger" scenario where a trigger transitions
                // to a state that is immediately transitioned back via another trigger (e.g. IDLE <--> State).
                else if (!tt.anyState && tt.fullPathHash != m_TransitionHash[layer] && (!m_DestinationStateToTransitionInfo.TryGetValue(layer, out var layerTransitions) ||
                    layerTransitions.ContainsKey(nt.fullPathHash)))
                {
                    // first time in this transition for this layer
                    m_TransitionHash[layer] = tt.fullPathHash;
                    m_AnimationHash[layer] = 0;
                    // Transitioning from state
                    animState.StateHash = tt.fullPathHash;
                    animState.CrossFade = false;
                    animState.Transition = true;
                    animState.NormalizedTime = tt.normalizedTime;
                    if (layerTransitions != null)
                    {
                        animState.DestinationStateHash = nt.fullPathHash;
                    }
                    stateChangeDetected = true;
                    //Debug.Log($"[Transition] TI-Duration: ({tt.duration}) | TI-Norm: ({tt.normalizedTime}) | From-Hash: ({m_AnimationHash[layer]}) |SI-FPHash: ({st.fullPathHash}) | SI-Norm: ({st.normalizedTime})");
                }
            }
            else
            {
                if (st.fullPathHash != m_AnimationHash[layer])
                {
                    m_TransitionHash[layer] = 0;
                    m_AnimationHash[layer] = st.fullPathHash;
                    // first time in this animation state
                    if (m_AnimationHash[layer] != 0)
                    {
                        // came from another animation directly - from Play()
                        animState.StateHash = st.fullPathHash;
                        animState.NormalizedTime = st.normalizedTime;
                    }
                    stateChangeDetected = true;
                    //Debug.Log($"[State] From-Hash: ({m_AnimationHash[layer]}) |SI-FPHash: ({st.fullPathHash}) | SI-Norm: ({st.normalizedTime})");
                }
            }
            if (stateChangeDetected)
            {
                m_AnimationMessage.AnimationStates[m_AnimationMessage.IsDirtyCount] = animState;
                m_AnimationMessage.IsDirtyCount++;
            }
        }

        /// <summary>
        /// Checks for changes in both Animator parameters and state.
        /// </summary>
        /// <remarks>
        /// This is only invoked by clients that are the owner when not in server authoritative mode
        /// or by the server itself when in server authoritative mode.
        /// </remarks>
        internal void CheckForAnimatorChanges()
        {
            if (CheckParametersChanged())
            {
                SendParametersUpdate();
            }

            if (m_Animator.runtimeAnimatorController == null)
            {
                if (LocalNetworkManager.LogLevel == LogLevel.Developer)
                {
                    Debug.LogError($"[{GetType().Name}] Could not find an assigned {nameof(RuntimeAnimatorController)}! Cannot check {nameof(Animator)} for changes in state!");
                }
                return;
            }

            // Reset the dirty count before checking for AnimationState updates
            m_AnimationMessage.IsDirtyCount = 0;

            // This sends updates only if a layer's state has changed
            for (int layer = 0; layer < m_Animator.layerCount; layer++)
            {
                CheckForStateChange(layer);
            }

            // Send an AnimationMessage only if there are dirty AnimationStates to send
            if (m_AnimationMessage.IsDirtyCount > 0)
            {
                if (DistributedAuthorityMode)
                {
                    SendAnimStateRpc(m_AnimationMessage);
                }
                else if (!IsServer && IsOwner)
                {
                    SendServerAnimStateRpc(m_AnimationMessage);
                }
                else
                {
                    // Just notify all remote clients and not the local server
                    m_TargetGroup.Clear();
                    foreach (var clientId in LocalNetworkManager.ConnectionManager.ConnectedClientIds)
                    {
                        if (clientId == LocalNetworkManager.LocalClientId || !NetworkObject.Observers.Contains(clientId))
                        {
                            continue;
                        }
                        m_TargetGroup.Add(clientId);
                    }
                    m_RpcParams.Send.Target = m_TargetGroup.Target;
                    SendClientAnimStateRpc(m_AnimationMessage, m_RpcParams);
                }
            }
        }

        private void SendParametersUpdate(RpcParams rpcParams = default, bool sendDirect = false)
        {
            WriteParameters(ref m_ParameterWriter);

            var parametersMessage = new ParametersUpdateMessage
            {
                Parameters = m_ParameterWriter.ToArray()
            };
            if (DistributedAuthorityMode)
            {
                if (IsOwner)
                {
                    SendParametersUpdateRpc(parametersMessage);
                }
                else
                {
                    Debug.LogError($"[{name}][Client-{LocalNetworkManager.LocalClientId}] Attempting to send parameter updates but not the owner!");
                }
            }
            else
            {
                if (!IsServer)
                {
                    SendServerParametersUpdateRpc(parametersMessage);
                }
                else
                {
                    if (sendDirect)
                    {
                        SendClientParametersUpdateRpc(parametersMessage, rpcParams);
                    }
                    else
                    {
                        m_NetworkAnimatorStateChangeHandler.SendParameterUpdate(parametersMessage, rpcParams);
                    }
                }
            }
        }

        /// <summary>
        /// Helper function to get the cached value
        /// </summary>
        private unsafe T GetValue<T>(ref AnimatorParamCache animatorParamCache)
        {
            T currentValue;
            fixed (void* value = animatorParamCache.Value)
            {
                currentValue = UnsafeUtility.ReadArrayElement<T>(value, 0);
            }
            return currentValue;
        }

        /// <summary>
        /// Checks if any of the Animator's parameters have changed
        /// If so, it fills out m_ParametersToUpdate with the indices of the parameters
        /// that have changed.  Returns true if any parameters changed.
        /// </summary>
        private unsafe bool CheckParametersChanged()
        {
            m_ParametersToUpdate.Clear();
            for (int i = 0; i < m_CachedAnimatorParameters.Length; i++)
            {
                ref var cacheValue = ref UnsafeUtility.ArrayElementAsRef<AnimatorParamCache>(m_CachedAnimatorParameters.GetUnsafePtr(), i);

                if (cacheValue.Exclude)
                {
                    continue;
                }

                // If a parameter gets controlled by a curve during runtime after initialization of NetworkAnimator
                // then ignore changes to this parameter. We are not removing the parameter in the event that
                // it no longer is controlled by a curve.
                if (m_Animator.IsParameterControlledByCurve(cacheValue.Hash))
                {
                    continue;
                }
                var hash = cacheValue.Hash;
                if (cacheValue.Type == AnimationParamEnumWrapper.AnimatorControllerParameterInt)
                {
                    var valueInt = m_Animator.GetInteger(hash);
                    var currentValue = GetValue<int>(ref cacheValue);
                    if (currentValue != valueInt)
                    {
                        m_ParametersToUpdate.Add(i);
                        continue;
                    }
                }
                else if (cacheValue.Type == AnimationParamEnumWrapper.AnimatorControllerParameterBool)
                {
                    var valueBool = m_Animator.GetBool(hash);
                    var currentValue = GetValue<bool>(ref cacheValue);
                    if (currentValue != valueBool)
                    {
                        m_ParametersToUpdate.Add(i);
                        continue;
                    }
                }
                else if (cacheValue.Type == AnimationParamEnumWrapper.AnimatorControllerParameterFloat)
                {
                    var valueFloat = m_Animator.GetFloat(hash);
                    var currentValue = GetValue<float>(ref cacheValue);
                    if (currentValue != valueFloat)
                    {
                        m_ParametersToUpdate.Add(i);
                        continue;
                    }
                }
            }
            return m_ParametersToUpdate.Count > 0;
        }

        /// <summary>
        /// Writes all the Animator's parameters
        /// This uses the <see cref="m_ParametersToUpdate"/> list to write out only
        /// the parameters that have changed
        /// </summary>
        private unsafe void WriteParameters(ref FastBufferWriter writer)
        {
            writer.Seek(0);
            writer.Truncate();
            // Write out how many parameter entries to read
            BytePacker.WriteValuePacked(writer, (uint)m_ParametersToUpdate.Count);
            foreach (var parameterIndex in m_ParametersToUpdate)
            {
                ref var cacheValue = ref UnsafeUtility.ArrayElementAsRef<AnimatorParamCache>(m_CachedAnimatorParameters.GetUnsafePtr(), parameterIndex);

                if (cacheValue.Exclude)
                {
                    Debug.LogWarning($"Parameter hash:{cacheValue.Hash} should be excluded but is in the parameters to update list when writing parameter values!");
                    continue;
                }

                var hash = cacheValue.Hash;
                BytePacker.WriteValuePacked(writer, (uint)parameterIndex);
                if (cacheValue.Type == AnimationParamEnumWrapper.AnimatorControllerParameterInt)
                {
                    var valueInt = m_Animator.GetInteger(hash);
                    fixed (void* value = cacheValue.Value)
                    {
                        UnsafeUtility.WriteArrayElement(value, 0, valueInt);
                        BytePacker.WriteValuePacked(writer, (uint)valueInt);
                    }
                }
                else if (cacheValue.Type == AnimationParamEnumWrapper.AnimatorControllerParameterBool)
                {
                    var valueBool = m_Animator.GetBool(hash);
                    fixed (void* value = cacheValue.Value)
                    {
                        UnsafeUtility.WriteArrayElement(value, 0, valueBool);
                        BytePacker.WriteValuePacked(writer, valueBool);
                    }
                }
                else if (cacheValue.Type == AnimationParamEnumWrapper.AnimatorControllerParameterFloat)
                {
                    var valueFloat = m_Animator.GetFloat(hash);
                    fixed (void* value = cacheValue.Value)
                    {
                        UnsafeUtility.WriteArrayElement(value, 0, valueFloat);
                        BytePacker.WriteValuePacked(writer, valueFloat);
                    }
                }
            }
        }

        /// <summary>
        /// Reads all parameters that were updated and applies the values
        /// </summary>
        private unsafe void ReadParameters(FastBufferReader reader)
        {
            ByteUnpacker.ReadValuePacked(reader, out uint totalParametersToRead);
            var totalParametersRead = 0;

            while (totalParametersRead < totalParametersToRead)
            {
                ByteUnpacker.ReadValuePacked(reader, out uint parameterIndex);

                // Do bounds check prior to getting the element as a reference at that index.
                if (parameterIndex >= m_CachedAnimatorParameters.Length)
                {
                    NetworkManager.Log.ErrorServer(new Logging.Context(LogLevel.Error, $"[{nameof(NetworkAnimator)}][{name}] Invalid index of {parameterIndex} was received when there are only {m_CachedAnimatorParameters.Length} parameters. Ignoring the remainger of this {nameof(ParametersUpdateMessage)}!"));
                    return;
                }
                ref var cacheValue = ref UnsafeUtility.ArrayElementAsRef<AnimatorParamCache>(m_CachedAnimatorParameters.GetUnsafePtr(), (int)parameterIndex);
                var hash = cacheValue.Hash;
                if (cacheValue.Type == AnimationParamEnumWrapper.AnimatorControllerParameterInt)
                {
                    ByteUnpacker.ReadValuePacked(reader, out uint newValue);
                    m_Animator.SetInteger(hash, (int)newValue);
                    fixed (void* value = cacheValue.Value)
                    {
                        UnsafeUtility.WriteArrayElement(value, 0, newValue);
                    }
                }
                else if (cacheValue.Type == AnimationParamEnumWrapper.AnimatorControllerParameterBool)
                {
                    ByteUnpacker.ReadValuePacked(reader, out bool newBoolValue);
                    m_Animator.SetBool(hash, newBoolValue);
                    fixed (void* value = cacheValue.Value)
                    {
                        UnsafeUtility.WriteArrayElement(value, 0, newBoolValue);
                    }
                }
                else if (cacheValue.Type == AnimationParamEnumWrapper.AnimatorControllerParameterFloat)
                {
                    ByteUnpacker.ReadValuePacked(reader, out float newFloatValue);
                    m_Animator.SetFloat(hash, newFloatValue);
                    fixed (void* value = cacheValue.Value)
                    {
                        UnsafeUtility.WriteArrayElement(value, 0, newFloatValue);
                    }
                }
                totalParametersRead++;
            }
        }

        /// <summary>
        /// Applies the ParametersUpdateMessage state to the Animator
        /// </summary>
        internal unsafe void UpdateParameters(ref ParametersUpdateMessage parametersUpdate)
        {
            if (parametersUpdate.Parameters != null && parametersUpdate.Parameters.Length != 0)
            {
                // We use a fixed value here to avoid the copy of data from the byte buffer since we own the data
                fixed (byte* parameters = parametersUpdate.Parameters)
                {
                    var reader = new FastBufferReader(parameters, Allocator.None, parametersUpdate.Parameters.Length);
                    ReadParameters(reader);
                }
            }
        }

        /// <summary>
        /// Applies the AnimationState state to the Animator
        /// </summary>
        private void UpdateAnimationState(AnimationState animationState)
        {
            // Handle updating layer weights first.
            if (animationState.Layer < m_LayerWeights.Length)
            {
                if (m_LayerWeights[animationState.Layer] != animationState.Weight)
                {
                    m_Animator.SetLayerWeight(animationState.Layer, animationState.Weight);
                    m_LayerWeights[animationState.Layer] = animationState.Weight;
                }
            }

            // If there is no state transition then return
            if (animationState.StateHash == 0 && !animationState.Transition)
            {
                return;
            }

            var currentState = m_Animator.GetCurrentAnimatorStateInfo(animationState.Layer);
            // If it is a transition, then we are synchronizing transitions in progress when a client late joins
            if (animationState.Transition && !animationState.CrossFade)
            {
                // At this point all entries in the lookup table should be valid.
                // Look up the transition info for this layer and destination state.
                if (m_DestinationStateToTransitionInfo.ContainsKey(animationState.Layer))
                {
                    if (TryGetTransitionInfo(animationState.Layer, animationState.DestinationStateHash, animationState.StateHash, out var transitionInfo))
                    {
                        var onOriginatingState = currentState.shortNameHash == animationState.StateHash;
                        if (onOriginatingState || !m_Animator.IsInTransition(animationState.Layer))
                        {
                            // A late-joining client starts in its default state. CrossFade normalizes the duration to the
                            // current state's length, so enter the originating state first and apply it before cross-fading.
                            if (!onOriginatingState)
                            {
                                m_Animator.Play(animationState.StateHash, animationState.Layer, 0.0f);
                                m_Animator.Update(0.0f);
                            }
                            // Cross-fade from the current to the destination state for the transitions duration while starting at the server's current normalized time of the transition
                            m_Animator.CrossFade(transitionInfo.DestinationState, transitionInfo.TransitionDuration, transitionInfo.Layer, 0.0f, animationState.NormalizedTime);
                        }
                        else if (LocalNetworkManager.LogLevel == LogLevel.Developer)
                        {
                            NetworkLog.LogWarning($"Current State Hash ({currentState.fullPathHash}) != AnimationState.StateHash ({animationState.StateHash})");
                        }
                    }
                    else if (LocalNetworkManager.LogLevel == LogLevel.Developer)
                    {
                        NetworkLog.LogError($"[DestinationState To Transition Info] Layer ({animationState.Layer}) sub-table does not contain destination state ({animationState.DestinationStateHash})!");
                    }
                }
                // For reference, it is valid to have no transition information
                //else if (m_LocalNetworkManager.LogLevel == LogLevel.Developer)
                //{
                //    NetworkLog.LogError($"[DestinationState To Transition Info] Layer ({animationState.Layer}) does not exist!");
                //}
            }
            else if (animationState.Transition && animationState.CrossFade)
            {
                m_Animator.CrossFade(animationState.DestinationStateHash, animationState.Duration, animationState.Layer, animationState.NormalizedTime);
            }
            else
            {
                // Make sure we are not just updating the weight of a layer.
                if (currentState.fullPathHash != animationState.StateHash && m_Animator.HasState(animationState.Layer, animationState.StateHash))
                {
                    m_Animator.Play(animationState.StateHash, animationState.Layer, animationState.NormalizedTime);
                }
            }
        }

        /// <summary>
        /// Server-side animator parameter update request
        /// The server sets its local parameters and then forwards the message to the remaining clients
        /// </summary>
        [Rpc(SendTo.Server, AllowTargetOverride = true, InvokePermission = RpcInvokePermission.Owner)]
        private void SendServerParametersUpdateRpc(ParametersUpdateMessage parametersUpdate, RpcParams rpcParams = default)
        {
            if (IsServerAuthoritative())
            {
                m_NetworkAnimatorStateChangeHandler.SendParameterUpdate(parametersUpdate);
            }
            else
            {
                if (rpcParams.Receive.SenderClientId != OwnerClientId)
                {
                    return;
                }
                UpdateParameters(ref parametersUpdate);
                var connectedClientIds = LocalNetworkManager.ConnectionManager.ConnectedClientIds;
                if (connectedClientIds.Count <= (IsHost ? 2 : 1))
                {
                    return;
                }

                m_TargetGroup.Clear();
                foreach (var clientId in connectedClientIds)
                {
                    if (clientId == rpcParams.Receive.SenderClientId || clientId == NetworkManager.ServerClientId || !NetworkObject.Observers.Contains(clientId))
                    {
                        continue;
                    }
                    m_TargetGroup.Add(clientId);
                }

                m_RpcParams.Send.Target = m_TargetGroup.Target;
                m_NetworkAnimatorStateChangeHandler.SendParameterUpdate(parametersUpdate, m_RpcParams);
            }
        }

        /// <summary>
        /// Distributed Authority: Updates the client's animator's parameters
        /// </summary>
        [Rpc(SendTo.NotAuthority, AllowTargetOverride = true, InvokePermission = RpcInvokePermission.Owner)]
        internal void SendParametersUpdateRpc(ParametersUpdateMessage parametersUpdate, RpcParams rpcParams = default)
        {
            m_NetworkAnimatorStateChangeHandler.ProcessParameterUpdate(parametersUpdate);
        }

        /// <summary>
        /// Client-Server: Updates the client's animator's parameters
        /// </summary>
        [Rpc(SendTo.NotMe, AllowTargetOverride = true)]
        internal void SendClientParametersUpdateRpc(ParametersUpdateMessage parametersUpdate, RpcParams rpcParams = default)
        {
            var isServerAuthoritative = IsServerAuthoritative();
            if ((!isServerAuthoritative && !IsOwner) || (isServerAuthoritative && !IsServer))
            {
                m_NetworkAnimatorStateChangeHandler.ProcessParameterUpdate(parametersUpdate);
            }
        }

        /// <summary>
        /// Server-side animation state update request
        /// The server sets its local state and then forwards the message to the remaining clients
        /// </summary>
        [Rpc(SendTo.Server, AllowTargetOverride = true)]
        private void SendServerAnimStateRpc(AnimationMessage animationMessage, RpcParams rcParams = default)
        {
            if (IsServerAuthoritative())
            {
                m_NetworkAnimatorStateChangeHandler.SendAnimationUpdate(animationMessage);
            }
            else
            {
                if (rcParams.Receive.SenderClientId != OwnerClientId)
                {
                    return;
                }

                foreach (var animationState in animationMessage.AnimationStates)
                {
                    UpdateAnimationState(animationState);
                }

                var connectedClientIds = LocalNetworkManager.ConnectionManager.ConnectedClientIds;
                if (connectedClientIds.Count <= (IsHost ? 2 : 1))
                {
                    return;
                }

                m_TargetGroup.Clear();

                foreach (var clientId in connectedClientIds)
                {
                    if (clientId == rcParams.Receive.SenderClientId || clientId == NetworkManager.ServerClientId || !NetworkObject.Observers.Contains(clientId))
                    {
                        continue;
                    }
                    m_TargetGroup.Add(clientId);
                }
                m_RpcParams.Send.Target = m_TargetGroup.Target;
                m_NetworkAnimatorStateChangeHandler.SendAnimationUpdate(animationMessage, m_RpcParams);
            }
        }

        /// <summary>
        /// Client-Server: Internally-called RPC client-side receiving function to update animation states
        /// </summary>
        [Rpc(SendTo.NotServer, AllowTargetOverride = true)]
        internal void SendClientAnimStateRpc(AnimationMessage animationMessage, RpcParams rpcParams = default)
        {
            ProcessAnimStates(animationMessage);
        }

        /// <summary>
        /// Distributed Authority: Internally-called RPC non-authority receiving function to update animation states
        /// </summary>
        [Rpc(SendTo.NotAuthority, AllowTargetOverride = true, InvokePermission = RpcInvokePermission.Owner)]
        internal void SendAnimStateRpc(AnimationMessage animationMessage, RpcParams rpcParams = default)
        {
            ProcessAnimStates(animationMessage);
        }

        /// <summary>
        /// Process incoming <see cref="AnimationMessage"/>.
        /// </summary>
        /// <param name="animationMessage">The message to process.</param>
        private void ProcessAnimStates(AnimationMessage animationMessage)
        {
            if (HasAuthority)
            {
                if (LocalNetworkManager.LogLevel == LogLevel.Developer)
                {
                    var hostOrOwner = DistributedAuthorityMode ? "Owner" : "Host";
                    var clientServerOrDAMode = DistributedAuthorityMode ? "distributed authority" : "client-server";
                    NetworkLog.LogWarning($"Detected the {hostOrOwner} is sending itself animation updates in {clientServerOrDAMode} mode! Please report this issue.");
                }
                return;
            }

            foreach (var animationState in animationMessage.AnimationStates)
            {
                UpdateAnimationState(animationState);
            }
        }

        /// <summary>
        /// Server-side trigger state update request
        /// The server sets its local state and then forwards the message to the remaining clients
        /// </summary>
        [Rpc(SendTo.Server, AllowTargetOverride = true)]
        internal void SendServerAnimTriggerRpc(AnimationTriggerMessage animationTriggerMessage, RpcParams rpcParams = default)
        {
            // Ignore if a non-owner sent this.
            if (rpcParams.Receive.SenderClientId != OwnerClientId)
            {
                if (LocalNetworkManager.LogLevel == LogLevel.Developer)
                {
                    NetworkLog.LogWarning($"[Owner Authoritative] Detected the a non-authoritative client is sending the server animation trigger updates. If you recently changed ownership of the {name} object, then this could be the reason.");
                }
                return;
            }

            // set the trigger locally on the server
            InternalSetTrigger(animationTriggerMessage.Hash, animationTriggerMessage.IsTriggerSet);

            var connectedClientIds = LocalNetworkManager.ConnectionManager.ConnectedClientIds;

            m_TargetGroup.Clear();
            foreach (var clientId in connectedClientIds)
            {
                if (clientId == NetworkManager.ServerClientId || !NetworkObject.Observers.Contains(clientId))
                {
                    continue;
                }
                m_TargetGroup.Add(clientId);
            }
            if (IsServerAuthoritative())
            {
                m_NetworkAnimatorStateChangeHandler.QueueTriggerUpdateToClient(animationTriggerMessage, m_RpcParams);
            }
            else if (connectedClientIds.Count > (IsHost ? 2 : 1))
            {
                m_NetworkAnimatorStateChangeHandler.QueueTriggerUpdateToClient(animationTriggerMessage, m_RpcParams);
            }
        }

        private void InternalSetTrigger(int hash, bool isSet = true)
        {
            m_Animator.SetBool(hash, isSet);
        }

        /// <summary>
        /// Distributed Authority: Internally-called RPC client receiving function to update a trigger when the authority wants
        /// to forward a trigger to a client
        /// </summary>
        /// <param name="animationTriggerMessage">the payload containing the trigger data to apply</param>
        /// <param name="rpcParams">Defined as it's used to send the RPC to be invoked on this client</param>
        [Rpc(SendTo.NotAuthority, AllowTargetOverride = true, InvokePermission = RpcInvokePermission.Owner)]
        internal void SendAnimTriggerRpc(AnimationTriggerMessage animationTriggerMessage, RpcParams rpcParams = default)
        {
            InternalSetTrigger(animationTriggerMessage.Hash, animationTriggerMessage.IsTriggerSet);
        }

        /// <summary>
        /// Client Server: Internally-called RPC client receiving function to update a trigger when the server wants to forward
        ///  a trigger to a client
        /// </summary>
        /// <param name="animationTriggerMessage">the payload containing the trigger data to apply</param>
        /// <param name="rpcParams"> used to send the RPC to be invoked on this client</param>
        [Rpc(SendTo.NotServer, AllowTargetOverride = true)]
        internal void SendClientAnimTriggerRpc(AnimationTriggerMessage animationTriggerMessage, RpcParams rpcParams = default)
        {
            InternalSetTrigger(animationTriggerMessage.Hash, animationTriggerMessage.IsTriggerSet);
        }

        /// <summary>
        /// Sets the trigger for the associated animation
        /// </summary>
        /// <param name="triggerName">The string name of the trigger to activate</param>
        public void SetTrigger(string triggerName)
        {
            SetTrigger(Animator.StringToHash(triggerName));
        }

        /// <inheritdoc cref="SetTrigger(string)" />
        /// <param name="hash">The hash for the trigger to activate</param>
        /// <param name="setTrigger">sets (true) or resets (false) the trigger. The default is to set it (true).</param>
        public void SetTrigger(int hash, bool setTrigger = true)
        {
            if (!IsSpawned)
            {
                NetworkLog.LogError($"[{gameObject.name}] Cannot set a synchronized trigger when the {nameof(NetworkObject)} is not spawned!");
                return;
            }

            // MTT-3564:
            // After fixing the issue with trigger controlled Transitions being synchronized twice,
            // it exposed additional issues with this logic.  Now, either the owner or the server can
            // update triggers. Since server-side RPCs are immediately invoked, for a host a trigger
            // will happen when SendAnimTriggerClientRpc is called.  For a client owner, we call the
            // SendAnimTriggerServerRpc and then trigger locally when running in owner authority mode.
            var animTriggerMessage = new AnimationTriggerMessage() { Hash = hash, IsTriggerSet = setTrigger };
            if (DistributedAuthorityMode && HasAuthority)
            {
                m_NetworkAnimatorStateChangeHandler.QueueTriggerUpdateToClient(animTriggerMessage);
                InternalSetTrigger(hash, setTrigger);
            }
            else if (!DistributedAuthorityMode && (IsOwner || IsServer))
            {
                if (IsServer)
                {
                    m_NetworkAnimatorStateChangeHandler.QueueTriggerUpdateToClient(animTriggerMessage);
                    InternalSetTrigger(hash, setTrigger);
                }
                else
                {
                    m_NetworkAnimatorStateChangeHandler.QueueTriggerUpdateToServer(animTriggerMessage);
                    if (!IsServerAuthoritative())
                    {
                        InternalSetTrigger(hash, setTrigger);
                    }
                }
            }
        }

        /// <summary>
        /// Resets the trigger for the associated animation. See <see cref="SetTrigger(string)">SetTrigger</see> for more on how triggers are special
        /// </summary>
        /// <param name="triggerName">The string name of the trigger to reset</param>
        public void ResetTrigger(string triggerName)
        {
            ResetTrigger(Animator.StringToHash(triggerName));
        }

        /// <inheritdoc cref="ResetTrigger(string)" path="summary" />
        /// <param name="hash">The hash for the trigger to activate</param>
        public void ResetTrigger(int hash)
        {
            SetTrigger(hash, false);
        }

        /// <summary>
        /// Allows for the enabling or disabling the synchronization of a specific <see cref="UnityEngine.Animator"/> parameter.
        /// </summary>
        /// <param name="parameterName">The <see cref="string"/> name of the parameter.</param>
        /// <param name="isEnabled">Whether to enable or disable the synchronization of the parameter.</param>
        public void EnableParameterSynchronization(string parameterName, bool isEnabled)
        {
            EnableParameterSynchronization(Animator.StringToHash(parameterName), isEnabled);
        }

        /// <summary>
        /// Allows for the enabling or disabling the synchronization of a specific <see cref="UnityEngine.Animator"/> parameter.
        /// </summary>
        /// <param name="parameterNameHash">The hash value (from using <see cref="Animator.StringToHash(string)"/>) of the parameter name.</param>
        /// <param name="isEnabled">Whether to enable or disable the synchronization of the parameter.</param>
        public void EnableParameterSynchronization(int parameterNameHash, bool isEnabled)
        {
            var serverAuthoritative = OnIsServerAuthoritative();
            if (!IsSpawned || serverAuthoritative && IsServer || !serverAuthoritative && IsOwner)
            {
                for (int i = 0; i < m_CachedAnimatorParameters.Length; i++)
                {
                    var cachedParameter = m_CachedAnimatorParameters[i];
                    if (cachedParameter.Hash == parameterNameHash)
                    {
                        cachedParameter.Exclude = !isEnabled;
                        m_CachedAnimatorParameters[i] = cachedParameter;
                        break;
                    }
                }
            }
        }
    }
}
// COM_UNITY_MODULES_ANIMATION
#endif
