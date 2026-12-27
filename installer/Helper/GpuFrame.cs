namespace SpaceDeck.InstallHelper
{
    /// <summary>
    /// One frame of the app pipe (docs/PROTOCOL.md): <c>SetConfigRequest(GpuEnabled: isOn, Persist: false)</c>, written out by hand,
    /// as the helper has none of SpaceDeck's libraries. A test compares it with the real one.
    /// </summary>
    internal static class GpuFrame
    {
        public static byte[] For(bool isOn)
        {
            const byte Nil = 0xC0, False = 0xC2, True = 0xC3;
            return new byte[]
            {
                10, 0, 0, 0, // the length of what follows
                0x92, 5, // key 5 and its message
                0x97, Nil, Nil, Nil, Nil, False, Nil, isOn ? True : False, // interval, drives, network, controllers, persist, memory, GPUs
            };
        }
    }
}
