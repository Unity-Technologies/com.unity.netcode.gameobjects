using Unity.Netcode.Components;

namespace Tests.Manual.NetworkAnimatorTests
{
    public partial class OwnerNetworkAnimator : NetworkAnimator
    {
        protected override bool OnIsServerAuthoritative()
        {
            return false;
        }
    }
}
