using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Netcode.Components;
using Unity.Netcode.TestHelpers.Runtime;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity.Netcode.RuntimeTests
{
    /// <summary>
    /// Validates that an owner authoritative <see cref="NetworkTransform"/> keeps sending state updates, with ticks
    /// that keep increasing, after the owner's clock steps back.
    /// </summary>
    internal class NetworkTransformClockStepBackTests : NetcodeIntegrationTest
    {
        protected override int NumberOfClients => 1;

        // Far enough back to cover several ticks at any tick rate the tests run with.
        private const double k_StepBackSeconds = 0.5d;

        // Well under the one second between time syncs, which would move the clock forward again.
        private const float k_MoveSeconds = 0.3f;

        private const int k_MinimumStatesAfterStepBack = 3;

        private GameObject m_Prefab;

        internal class StateTickRecorder : NetworkTransform
        {
            public readonly List<int> ReceivedTicks = new List<int>();

            protected override void OnNetworkTransformStateUpdated(ref NetworkTransformState oldState, ref NetworkTransformState newState)
            {
                ReceivedTicks.Add(newState.NetworkTick);
                base.OnNetworkTransformStateUpdated(ref oldState, ref newState);
            }
        }

        protected override void OnServerAndClientsCreated()
        {
            m_Prefab = CreateNetworkObjectPrefab("ClockStepBack");
            var networkTransform = m_Prefab.AddComponent<StateTickRecorder>();
            networkTransform.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
            base.OnServerAndClientsCreated();
        }

        [UnityTest]
        public IEnumerator OwnerKeepsSendingAfterClockStepsBack()
        {
            var host = GetAuthorityNetworkManager();
            var client = GetNonAuthorityNetworkManager();
            var spawnedInstance = SpawnObject(m_Prefab, client);
            yield return WaitForSpawnedOnAllOrTimeOut(spawnedInstance);
            AssertOnTimeout($"Timed out waiting for {spawnedInstance.name} to spawn on all instances.");

            var networkObjectId = spawnedInstance.GetComponent<NetworkObject>().NetworkObjectId;
            var ownerInstance = client.SpawnManager.SpawnedObjects[networkObjectId].gameObject;
            var hostInstance = host.SpawnManager.SpawnedObjects[networkObjectId].GetComponent<StateTickRecorder>();

            var receivedAtSpawn = hostInstance.ReceivedTicks.Count;
            yield return WaitForConditionOrTimeOut(() =>
            {
                ownerInstance.transform.position += Vector3.right * 0.1f;
                return hostInstance.ReceivedTicks.Count > receivedAtSpawn;
            });
            AssertOnTimeout("Timed out waiting for the first state update from the owner.");

            // A time sync just applied leaves about a second before the next one.
            var syncCount = client.NetworkTimeSystem.SyncCount;
            yield return WaitForConditionOrTimeOut(() =>
            {
                ownerInstance.transform.position += Vector3.right * 0.1f;
                return client.NetworkTimeSystem.SyncCount != syncCount;
            });
            AssertOnTimeout("Timed out waiting for a time sync.");

            var lastTickBeforeStepBack = hostInstance.ReceivedTicks[hostInstance.ReceivedTicks.Count - 1];
            var receivedBeforeStepBack = hostInstance.ReceivedTicks.Count;
            client.NetworkTimeSystem.Reset(client.ServerTime.Time - k_StepBackSeconds, client.NetworkTimeSystem.LastSyncedRttSec);

            var endTime = Time.realtimeSinceStartup + k_MoveSeconds;
            while (Time.realtimeSinceStartup < endTime)
            {
                ownerInstance.transform.position += Vector3.right * 0.1f;
                yield return null;
            }

            var receivedAfterStepBack = hostInstance.ReceivedTicks.Count - receivedBeforeStepBack;
            Assert.GreaterOrEqual(receivedAfterStepBack, k_MinimumStatesAfterStepBack,
                $"The host received {receivedAfterStepBack} state updates in {k_MoveSeconds}s after the owner's clock stepped back.");

            var previousTick = lastTickBeforeStepBack;
            for (int i = receivedBeforeStepBack; i < hostInstance.ReceivedTicks.Count; i++)
            {
                Assert.Greater(hostInstance.ReceivedTicks[i], previousTick, $"State update {i} was sent with tick {hostInstance.ReceivedTicks[i]}, not after tick {previousTick}.");
                previousTick = hostInstance.ReceivedTicks[i];
            }
        }
    }
}
