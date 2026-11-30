namespace Unity.Netcode
{
    internal struct TimeSyncMessage : INetworkMessage, INetworkSerializeByMemcpy
    {
        public int Version => 0;

        public int Tick;

        public void Serialize(FastBufferWriter writer, int targetVersion)
        {
            BytePacker.WriteValueBitPacked(writer, Tick);
        }

        public bool Deserialize(FastBufferReader reader, ref NetworkContext context, int receivedMessageVersion)
        {
            var networkManager = (NetworkManager)context.SystemOwner;
            if (!networkManager.IsClient)
            {
                return false;
            }
            ByteUnpacker.ReadValueBitPacked(reader, out Tick);
            return true;
        }

        public void Handle(ref NetworkContext context)
        {
            var networkManager = (NetworkManager)context.SystemOwner;
            var time = new NetworkTime(networkManager.NetworkTickSystem.TickRate, Tick);
            networkManager.NetworkTimeSystem.SyncCount++;
            if (networkManager.CMBServiceConnection)
            {
                UnityEngine.Debug.Log($"[CMBDBG][Client-{networkManager.LocalClientId}] TimeSync #{networkManager.NetworkTimeSystem.SyncCount} rt={UnityEngine.Time.realtimeSinceStartupAsDouble:F4} tick={Tick} received={time.Time:F4} current={networkManager.ServerTime.Time:F4} diff={time.Time - networkManager.ServerTime.Time:F4} rtt={networkManager.NetworkConfig.NetworkTransport.GetCurrentRtt(context.SenderId)}ms");
            }
            networkManager.NetworkTimeSystem.Sync(time.Time, networkManager.NetworkConfig.NetworkTransport.GetCurrentRtt(context.SenderId) / 1000d);
        }
    }
}
