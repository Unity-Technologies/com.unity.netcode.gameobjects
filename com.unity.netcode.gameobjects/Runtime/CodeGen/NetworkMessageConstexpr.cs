using ConstexprLib;
using UnityEngine;

namespace Unity.Netcode.CodeGen
{
    internal partial class NetworkMessageConstexpr
    {
        [Constexpr(GeneratedVisibility.Private)]
        private static void Make_Register()
        {
            Constexpr.AddAttribute<RuntimeInitializeOnLoadMethodAttribute>();
            foreach (var type in Constexpr.GetTypesInAssembly<INetworkMessage>(false))
            {
                ILPPMessageProvider.__network_message_types.Add(new NetworkMessageManager.MessageWithHandler
                {
                    MessageType = typeof(Constexpr.DynamicTypePlaceholder),
                    Handler = Constexpr.EmitAs<NetworkMessageManager.MessageHandler>("NetworkMessageManager.ReceiveMessage<{typeof(type)}>"),
                    GetVersion = Constexpr.EmitAs<NetworkMessageManager.VersionGetter>("NetworkMessageManager.CreateMessageAndGetVersion<{typeof(type)}>")
                });
            }
        }
    }
}
