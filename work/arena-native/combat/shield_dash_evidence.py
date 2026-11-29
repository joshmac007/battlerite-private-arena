"""Read the public v409/v410 travel, carry, stun and equipped-rite state."""
DASH, CARRY, STUN, RITES = 1029498819, 1902894321, 34, 1492120810
HEROIC_CHARGE = 1629871224
ABILITY = 1546404495
SNARE, DIZZYING_DASH = 37, 2052646879
EXTENDED_DASH, EXTENDED_ABILITY, RAGING_RAM = 925881823, 1860143224, 1945460476


def entity_id(bits):
    return bits.get(10), bits.get(8)


def state_fields(bits, ends, widths):
    values = {}
    if not bits.get(1):
        return values
    bits.get(1)  # These fields have the same visibility for both recipients.
    start = 0
    for end in ends:
        if start == 0 or bits.get(1):
            for slot in range(start, end):
                if bits.get(1):
                    width = widths[slot]
                    if width == "label":
                        raise ValueError("Unexpected localized override on stock travel status")
                    values[slot] = width(bits) if callable(width) else bits.get(width)
        start = end
    return values


def read_dash_travel_fields(bits):
    return state_fields(bits,(6,9,18,19),(12,10,entity_id,"label",1,1,7,18,32,7,11,19,10,
                        lambda b: (b.get(16)/100-300,b.get(16)/100-300),entity_id,entity_id,14,1,1))


def read_cast_states(kind, bits):
    if kind in (DASH,EXTENDED_DASH,HEROIC_CHARGE):
        fields=read_dash_travel_fields(bits)
        return fields.get(15),fields.get(14),fields.get(16),fields.get(13)
    fields=state_fields(bits,(2,4,9),("label",1,7,18,7,19,entity_id,entity_id,14))
    return fields.get(7),fields.get(6),fields.get(8),None


def rite_list(bits,types):
    value=bits.get(8)
    if value & 1 or value >= 128:
        raise ValueError("Unexpected equipped battlerite list length")
    return [types[bits.get(14)] for _ in range(value//2)]


class EquippedRites:
    def __init__(self, types):
        self.types=types
        self.rite_children={}
        self.rites={}

    def snapshot(self,removed,changes):
        for entity,generation,_ in removed:
            old=self.rite_children.get(entity)
            if old and old[0]==generation:
                del self.rite_children[entity]
                self.rites.pop(old[1],None)
        # Resolve all supplied loadout updates before inspecting casts in this snapshot.
        for entity,generation,wire,bits in changes:
            kind=self.types[wire] if wire and wire<len(self.types) else None
            if wire and entity in self.rite_children and (kind!=RITES or self.rite_children[entity][0]!=generation):
                _,old_owner=self.rite_children.pop(entity)
                self.rites.pop(old_owner,None)
            if kind==RITES:
                if self.rite_children.get(entity,(None,None))[0]!=generation:
                    self.rite_children[entity]=(generation,None)
            if entity in self.rite_children:
                gen,old_owner=self.rite_children[entity]
                fields=state_fields(bits,(2,),(entity_id,lambda b:rite_list(b,self.types)))
                owner=fields.get(0,old_owner)
                self.rite_children[entity]=(gen,owner)
                if owner is not None and 1 in fields:self.rites[owner]=fields[1]


class ShieldDashEvidence:
    def __init__(self, types, travel_type=DASH, ability_type=ABILITY):
        self.types=types
        self.travel_type=travel_type
        self.ability_type=ability_type
        self.loadouts=EquippedRites(types)
        self.releases={}
        self.latest_by_actor={}
        self.seen_statuses=set()
        self.live_effects={}

    def snapshot(self,tick,removed,changes):
        for entity,generation,_ in removed:
            effect=self.live_effects.pop((entity,generation),None)
            if effect is not None:
                effect["removedTick"]=tick
        self.loadouts.snapshot(removed,changes)
        effects=[(self.types[wire],(entity,generation),bits) for entity,generation,wire,bits in changes
                 if wire and wire<len(self.types) and self.types[wire] in (self.travel_type,CARRY,STUN,SNARE)]
        # Travel can share a tick with a contact. Process the new cast first.
        for kind,key,bits in sorted(effects,key=lambda item:item[0]!=self.travel_type):
            if key in self.seen_statuses:continue
            if kind==SNARE:
                fields=state_fields(bits,(3,5,10),(7,"label",1,7,18,7,19,entity_id,entity_id,14))
                owner,target,ability_wire=fields.get(8),fields.get(7),fields.get(9)
                if not ability_wire or self.types[ability_wire] not in (self.ability_type,DIZZYING_DASH):continue
            else:
                owner,target,ability_wire,endpoint=read_cast_states(kind,bits)
                if not ability_wire or self.types[ability_wire]!=self.ability_type:continue
            if owner is None:continue
            self.seen_statuses.add(key)
            if kind==self.travel_type:
                item={"tick":tick,"entity":key[0],"generation":key[1],"owner":owner,
                      "targetPosition":endpoint,"equippedBattlerites":self.loadouts.rites.get(owner),
                      "carry":None,"stun":None,"snare":None}
                self.releases[key]=item
                self.latest_by_actor[owner]=item
            else:
                cast=self.latest_by_actor.get(owner)
                slot={CARRY:"carry",STUN:"stun",SNARE:"snare"}[kind]
                if cast and cast[slot] is None and 0<=tick-cast["tick"]<=16:
                    cast[slot]={"tick":tick,"target":target,"entity":key[0],"generation":key[1],"removedTick":None}
                    self.live_effects[key]=cast[slot]
                    if kind==SNARE:
                        cast[slot].update(sourceType=self.types[ability_wire],
                            durationSeconds=fields[4]/100 if 4 in fields else None,
                            factor=fields[0]/100 if 0 in fields else None)
