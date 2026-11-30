// LSB-first bit writer matching StunNetwork.NetBufferIn (and the existing host's Bits class):
// bit i of the stream is bit (i&7) of byte (i>>3). Ranged integers use the minimal width of
// (max-min), as NetBufferIn.ReadRangedInteger reads them.
using System;

namespace DataHost
{
    public sealed class BitWriter
    {
        byte[] buf;
        public int Length{get;private set;}
        public BitWriter(int capacityBytes=256){buf=new byte[Math.Max(16,capacityBytes)];}
        // Pre-loads the buffer: bits skipped by alignment padding keep this content (stale pad bits).
        public BitWriter(byte[] fill,int capacityBytes=256):this(Math.Max(capacityBytes,fill==null?0:fill.Length+16)){if(fill!=null)Array.Copy(fill,buf,fill.Length);}

        void Ensure(int bits){int need=(bits+7)/8+8;if(need>buf.Length)Array.Resize(ref buf,Math.Max(need,buf.Length*2));}
        public static int WidthOf(int min,int max){uint range=(uint)(max-min);int n=0;while(range!=0){n++;range>>=1;}return n;}

        public void Write(uint value,int bits)
        {
            if(bits<0 || bits>32)throw new ArgumentOutOfRangeException("bits");
            Ensure(Length+bits);
            for(int i=0;i<bits;i++,Length++){
                int bit=(int)((value>>i)&1u);
                if(bit!=0)buf[Length>>3]|=(byte)(1<<(Length&7));
                else buf[Length>>3]&=(byte)~(1<<(Length&7));
            }
        }
        public void WriteBool(bool v){Write(v?1u:0u,1);}
        public void WriteRanged(int min,int max,int value)
        {
            if(value<min || value>max)throw new ArgumentOutOfRangeException("value",value+" not in ["+min+","+max+"]");
            Write((uint)(value-min),WidthOf(min,max));
        }
        // Appends whole bytes (an entity entry is appended as (bits+7)/8 bytes, pad bits included).
        public void WriteBytes(byte[] data,int count){for(int i=0;i<count;i++)Write(data[i],8);}
        public void WriteBits(byte[] data,int bits){for(int i=0;i<bits;i+=8)Write(data[i>>3],Math.Min(8,bits-i));}

        // Raw access for handing the buffer to the retail writer (alignment-sensitive values).
        internal byte[] Buffer{get{return buf;}}
        internal void Replace(byte[] data,int lengthBits){Ensure(lengthBits);Array.Copy(data,buf,Math.Min(data.Length,buf.Length));Length=lengthBits;}

        public byte[] ToArray(){var r=new byte[(Length+7)/8];Array.Copy(buf,r,r.Length);return r;}
    }
}
