// Minimal runtime example: spawn a retail Projectile type and a Character type from data, set a few
// fields, build a snapshot for two clients, decode it back with EntityCodec and print it.
using System;
using System.IO;
using System.Linq;
using Gameplay;
using MathCore;
using StunNetwork;

namespace DataHost
{
    static class RuntimeExample
    {
        static readonly TextWriter Out=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
        static int Main(){RetailBoot.Install();return Run();}

        static int Run()
        {
            var schema=NetworkSchema.Default;
            var catalog=RetailCatalog.Load(RetailPaths.GameRoot);
            Func<RetailType,bool> net=t=>schema.ByTypeId(t.Id)!=null;
            var projectile=catalog.Find("SoulBolt")??catalog.Types.First(t=>net(t) && t.Is("Projectile"));
            var character=catalog.Types.FirstOrDefault(t=>net(t) && t.IsCharacterPath && t.Name=="Psychopomp")??catalog.Types.First(t=>net(t) && t.IsCharacterPath && t.Is("Character"));
            Out.WriteLine("Projectile type: "+projectile+"\nCharacter type:  "+character);

            var world=new World(schema,catalog);
            var owner=world.AddClient(0);        // the champion's user (Local snapshots)
            var other=world.AddClient(1);        // an opponent
            world.BeginFrame(100,3390);

            var hero=world.Spawn(character,new SpawnParams{Owner=0});
            if(hero.Has("Team"))hero.Set("Team",1);
            if(hero.Has("Health"))hero.Set("Health",180f);
            var bolt=world.Spawn(projectile,new SpawnParams{Owner=0});
            foreach(var name in new[]{"Owner","Source","Caster"})if(bolt.Has(name) && bolt.Field(name).ValueType==GameValueType.GameObjectId){bolt.Set(name,hero);break;}
            Out.WriteLine("Spawned "+hero+" and "+bolt);

            Dump(world,world.BuildSnapshot(owner),"tick 100 -> owner (spawns)");
            Dump(world,world.BuildSnapshot(other),"tick 100 -> other (spawns)");

            world.BeginFrame();
            if(hero.Has("Health"))hero.Set("Health",151.5f);
            Dump(world,world.BuildSnapshot(owner),"tick 101 -> owner (update)");
            world.BeginFrame();
            world.Remove(bolt);
            Dump(world,world.BuildSnapshot(other),"tick 102 -> other (removal; other also gets tick 101's health change)");
            return 0;
        }

        static void Dump(World world,Snapshot s,string title)
        {
            Out.WriteLine("\n== "+title+": seq "+s.Seq+" tick "+s.Tick+" ms "+s.Ms+" world "+s.WorldBits+" bits, packet "+s.Packet().Length+" bytes");
            foreach(var r in s.Removals)Out.WriteLine("  remove "+r.Index+"/"+r.Generation);
            // Parse the envelope back like ReplayReader does and decode every entry with EntityCodec.
            var codec=new EntityCodec(world.Schema);
            var r2=new NetBufferIn(s.WorldBytes,s.WorldBits,0);
            r2.ReadBoolean();int tick=r2.ReadRangedInteger(0,131071),ms=r2.ReadRangedInteger(0,4194303);
            int removals=r2.ReadRangedInteger(0,63);
            for(int i=0;i<removals;i++){r2.ReadRangedInteger(0,1023);r2.ReadRangedInteger(0,255);if(r2.ReadBoolean())throw new Exception("payload not expected here");}
            int count=r2.ReadRangedInteger(0,1023);
            Out.WriteLine("  parsed back: tick "+tick+" ms "+ms+" removals "+removals+" entries "+count);
            for(int i=0;i<count;i++){
                int len=r2.ReadRangedInteger(0,16383);
                var bytes=r2.ReadBytes((len+7)/8);
                var b=new NetBufferIn(bytes,len,0);
                bool spawn;int index,gen,wire;EntityCodec.PeekHeader(ref b,out spawn,out index,out gen,out wire);
                var e=codec.Decode(new NetBufferIn(bytes,len,0),spawn?0:world[index].Schema.Wire);
                Out.WriteLine("  "+(e.Spawn?"SPAWN ":"update ")+e.Index+(e.Spawn?"/"+e.Generation:"")+" "+e.Schema.Name+" ("+len+" bits) hasFields="+e.HasFields+" local="+e.Local);
                foreach(int k in e.PresentSlots())Out.WriteLine("      "+e.Schema.Fields[k].Label+" = "+e.Values[k]+(e.Items[k]!=null?" items="+e.Items[k].Length:""));
            }
        }
    }
}
