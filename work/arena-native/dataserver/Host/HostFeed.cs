// DATAHOST_MODE=all support: feeding the shared World from one recipient's legacy entries.
//
// The legacy writers are used as value producers. Each recipient's decoded entries are applied to the one
// World (Entity.ApplyEntry: list deltas merged as the client does, component flag and payload, byte-mode
// touches incl. element-level touches for StateList rows). Per-recipient values: the first recipient that
// carries an entity in a frame defines the shared value; a later recipient whose value differs gets a
// per-recipient override (Entity.ApplyEntryFor), e.g. the init frame's permuted user rows. Ownership (Local=1)
// is per entry: the recipient that receives Local=1 becomes the owner; a Local=0 entry only clears its own
// ownership (the owner-only AbilityStateSystem initializer vs the others' stock child spawn).
using System.Collections.Generic;
using Gameplay;

namespace DataHost.Host
{
    sealed class HostFeed
    {
        readonly World world;
        readonly HashSet<int> fedThisFrame=new HashSet<int>();
        int frame=-1;
        public HostFeed(World w){world=w;}

        // Returns the World entity, or null when an update targets an unknown index.
        public Entity Feed(ClientView client,EntityEntry e)
        {
            if(world.Frame!=frame){frame=world.Frame;fedThisFrame.Clear();}
            var ent=world[e.Index];
            if(e.Spawn && (ent==null || ent.Generation!=e.Generation || ent.Schema!=e.Schema)){
                if(ent!=null)world.Discard(ent);                     // index reuse without a removal on the wire
                ent=world.Spawn(e.Schema,e.Index,e.Generation);
            }
            else if(e.Spawn)client.Forget(e.Index);                  // full re-spawn of a live entity (or first sight)
            if(ent==null)return null;
            int r=client.Id;
            if(e.HasFields){if(e.Local)ent.Owner=r;else if(ent.Owner==r)ent.Owner=-1;}
            if(fedThisFrame.Add(e.Index))ent.ApplyEntry(e,true,r);
            else ent.ApplyEntryFor(r,e,true);
            return ent;
        }
    }
}
