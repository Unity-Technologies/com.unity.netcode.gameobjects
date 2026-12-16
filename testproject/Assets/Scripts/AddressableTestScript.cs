#if TESTPROJECT_USE_ADDRESSABLES
using Unity.Netcode;

namespace DefaultNamespace
{
    public partial class AddressableTestScript : NetworkBehaviour
    {
        public int AnIntVal;
        public string AStringVal;

        public string GetValue()
        {
            return AStringVal + AnIntVal.ToString();
        }
    }
}
#endif
