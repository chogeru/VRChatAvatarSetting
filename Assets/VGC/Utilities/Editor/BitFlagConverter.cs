namespace VGC.Utilities.Editor
{
    public static class BitFlagConverter
    {
        private const int IntBitCount = 32;
        private const int ByteBitCount = 8;
    
        private static bool[] ToBoolFlags(int bitFlag)
        {
            var flags = new bool[IntBitCount];

            for (int i = 0; i < flags.Length; i++)
            {
                flags[i] = (bitFlag & (1 << i)) != 0;
            }
            
            return flags;
        }
        
        private static bool[] ToBoolFlags(byte data)
        {
            var flags = new bool[ByteBitCount];

            for (int i = 0; i < flags.Length; i++)
            {
                flags[i] = (data & (1 << i)) != 0;
            }

            return flags;
        }
        
        private static int ToInt(bool[] sources)
        {
            int result = 0b0;
            int index = IntBitCount - sources.Length;

            if (sources.Length <= 0)
            {
                return result;
            }

            foreach (var source in sources)
            {
                if (source)
                {
                    result |= 1 << index;
                }

                index++;
            }

            return result;
        }
        
        private static byte ToByte(bool[] sources)
        {
            byte result = 0x00;
            int index = ByteBitCount - sources.Length;

            if (sources.Length <= 0)
            {
                return result;
            }

            foreach (var source in sources)
            {
                if (source)
                {
                    result |= (byte)(1 << index);
                }

                index++;
            }

            return result;
        }
    }
}
