using System;
using System.IO;
internal sealed class ArenaMapSelection {
    internal const string Mount="37bc7bd5353c26b4e93cb844b3c67c12",Spirit="0f4882342aed82c4aa7da471c1990591";
    readonly byte[] source=Bytes(Mount), chosen;
    int loadCount, stateCount;
    public ArenaMapSelection(string map){if(map!=Mount && map!=Spirit)throw new ArgumentException("Unknown verified private map.");chosen=Bytes(map);}
    static byte[] Bytes(string guid){var a=new byte[16];for(int i=0;i<a.Length;i++)a[i]=Convert.ToByte(guid.Substring(i*2,2),16);return a;}
    static int Get(byte[] data,int bit,int width){
        if(bit<0 || bit+width>data.Length*8)throw new InvalidDataException();
        int value=0;for(int i=0;i<width;i++)value|=((data[(bit+i)>>3]>>((bit+i)&7))&1)<<i;return value;
    }
    void Replace(byte[] data,int bit){
        for(int i=0;i<16;i++)if(Get(data,bit+8*i,8)!=source[i])throw new InvalidDataException("Map field differs from the verified source map.");
        for(int i=0;i<128;i++){int at=bit+i, value=(chosen[i>>3]>>(i&7))&1;
            data[at>>3]=(byte)((data[at>>3]&~(1<<(at&7)))|(value<<(at&7)));}
    }
    public void Select(byte[] data){
        if(data.Length<10)return;
        if(Get(data,0,6)==3 && Get(data,38,8)==4){Replace(data,46);loadCount++;return;}
        int tick,ms;
        if(!NativeTrainingFrames.TryReadTick(data,out tick,out ms) || (tick!=294 && tick!=296 && tick!=298))return;
        // Entity zero, the BLC root, is the first length-prefixed spawn in these
        // verified baseline packets. Its MapAsset follows the rule entity ID.
        if(Get(data,94,1)!=1 || Get(data,95,10)!=0 || Get(data,105,8)!=1 || Get(data,113,14)!=16)throw new InvalidDataException("Unexpected private BLC baseline.");
        Replace(data,151);stateCount++;
    }
    public void Complete(){if(loadCount!=1||stateCount!=3)throw new InvalidDataException("Incomplete private map setup.");}
}

