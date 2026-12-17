using Unity.Netcode.Components;

namespace TestProject.ManualTests
{
    public partial class ClientNetworkTransform : NetworkTransform
    {
        protected override bool OnIsServerAuthoritative()
        {
            return false;
        }
    }
}
