// Value helpers: equality for list/table fields, coercion, and retail data (Gameplay.go.bin) state
// default strings to GameValues.
using System;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;

namespace DataHost
{
    public static class ValueOps
    {
        public static GameValue Coerce(GameValue v,GameValueType t,string label)
        {
            var c=v;
            if(c.TryConvertTo(t))return c;
            throw new InvalidOperationException(label+" expects "+t+", got "+v.Type);
        }

        public static bool ItemsEqual(GameValue[] a,GameValue[] b)
        {
            int na=a==null?0:a.Length,nb=b==null?0:b.Length;
            if(na!=nb)return false;
            for(int i=0;i<na;i++)if(!a[i].Equals(b[i]))return false;
            return true;
        }
        public static bool TablesEqual(StateTable[] a,StateTable[] b)
        {
            int na=a==null?0:a.Length,nb=b==null?0:b.Length;
            if(na!=nb)return false;
            for(int i=0;i<na;i++)if(!TableEqual(a[i],b[i]))return false;
            return true;
        }
        public static bool TableEqual(StateTable a,StateTable b)
        {
            if(ReferenceEquals(a,b))return true;
            var sa=a==null?null:a.Schema;var sb=b==null?null:b.Schema;
            if(sa!=sb)return false;
            if(sa==null)return true;
            for(int i=0;i<sa.Fields.Length;i++)if(!SlotEqual(a,b,i))return false;
            return true;
        }
        internal static bool SlotEqual(StateTable a,StateTable b,int i)
        {
            return a.Values[i].Equals(b.Values[i]) && ItemsEqual(a.Items[i],b.Items[i]) && TablesEqual(a.Tables[i],b.Tables[i]);
        }

        // Retail state default (string form from Gameplay.go.bin) as the field's GameValue type.
        // Returns false for types without a string form we can build (assets, lists, ...).
        public static bool TryParseDefault(RetailState s,FieldDescriptor f,out GameValue v)
        {
            v=f.Default;
            if(s==null || s.Value==null)return false;
            try{
                switch(f.ValueType){
                    case GameValueType.Float:v=GameValue.Create<float>((float)RetailValue.Float(s.Value));return true;
                    case GameValueType.Int:v=GameValue.Create<int>(RetailValue.Int(s.Value));return true;
                    case GameValueType.Byte:v=GameValue.Create<byte>((byte)RetailValue.Int(s.Value));return true;
                    case GameValueType.Short:v=GameValue.Create<short>((short)RetailValue.Int(s.Value));return true;
                    case GameValueType.Bool:v=GameValue.Create<bool>(RetailValue.Bool(s.Value));return true;
                    case GameValueType.Vector2:{var x=RetailValue.Vector2(s.Value);v=GameValue.Create<Vector2>(new Vector2((float)x.X,(float)x.Y));return true;}
                    case GameValueType.GameObjectTypeId:v=GameValue.Create<GameObjectTypeId>(new GameObjectTypeId(RetailValue.TypeId(s.Value)));return true;
                    case GameValueType.EnumValue:{var e=RetailValue.Enum(s.Value);v=GameValue.Create<EnumValue>(new EnumValue(((EnumValue)f.Default).EnumId,e.Value));return true;}
                    default:return false;
                }
            }catch(FormatException){return false;}
            catch(OverflowException){return false;}
        }

        // Create parameter values (RetailCreateParam.Value strings) use the same encoding.
        public static bool TryParse(string text,FieldDescriptor f,out GameValue v)
        {
            return TryParseDefault(new RetailState{Value=text},f,out v);
        }
    }
}
