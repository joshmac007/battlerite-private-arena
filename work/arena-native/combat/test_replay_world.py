"""Regression for a removed projectile and a new status in the same snapshot."""
import struct
import unittest
from unittest.mock import patch
import os
import tempfile
from pathlib import Path

from replay_world import Coverage, snapshots, resolved_snapshots, stock_types, stock_wire


def packed(fields):
    word=0
    bits=0
    for value,width in fields:
        word |= value << bits
        bits += width
    return word.to_bytes((bits+7)//8,"little"),bits


def snapshot_record(tick,kind):
    entry,length=packed([(1,1),(95,10),(4,8),(30,14)])
    data,bits=packed([(1,1),(tick,17),(1000,22),(1,6),(87,10),(3,8),(1,1),
                      (0,1),(1,32),(123,32),(kind,8),(1,1),(1,10),(length,14),
                      (int.from_bytes(entry,"little"),len(entry)*8)])
    blob=struct.pack("<BH",65,bits)+data
    return struct.pack("<Bffi",2,1.0,1.0,len(blob)*8)+blob


class ReplayWorldTests(unittest.TestCase):
    def test_private_types_are_appended_after_late_retail_battlerites(self):
        with tempfile.TemporaryDirectory() as folder:
            registry=Path(folder)/"NetworkStructure.bin"
            ids=(2052646879,1937802518,37,1945460476)
            registry.write_bytes(struct.pack("<ii",1,len(ids))+
                                 b"".join(struct.pack("<ii",32,id_) for id_ in ids))
            self.assertEqual([0,37,1945460476,2052646879,1937802518],stock_types(registry))

    def test_deltas_follow_live_generation_on_entity_reuse(self):
        frames=[
            (0,1,33,[],[(7,1,12,None)]),
            (0,2,66,[],[(7,None,0,None)]),
            (0,3,99,[(7,1,None)],[(7,2,19,None),(7,None,0,None)]),
            (0,4,132,[(7,1,None)],[(7,None,0,None)]),
            (0,5,165,[(7,2,None)],[(7,None,0,None)]),
        ]
        with patch("replay_world.snapshots",return_value=iter(frames)):
            gens=[[e[1] for e in changes] for *_,changes in resolved_snapshots(b"",Coverage(),None)]
        self.assertEqual([[1],[1],[2,2],[2],[None]],gens)

    @unittest.skipUnless(os.environ.get("BATTLERITE_TEST_REGISTRY"),"requires a retail network registry")
    def test_schema_bound_projectile_removal_followed_by_spawn(self):
        registry=Path(os.environ["BATTLERITE_TEST_REGISTRY"])
        wire=stock_wire(registry,143096614)
        ability=stock_wire(registry,375275413)
        entry,n=packed([(1,1),(95,10),(4,8),(30,14)])
        # Included non-boolean values each clear the native "use default" bit.
        fields=[(1,1),(0,1),(3,4),(0,11),(1,1),(0,1),(87,10),(3,8),(1,1),(0,1),(ability,14),(0,1)]
        data,bits=packed([(1,1),(48,17),(1000,22),(1,6),(87,10),(3,8),(1,1),(1,1),(wire,14),
                          *fields,(1,10),(n,14),(int.from_bytes(entry,"little"),len(entry)*8)])
        blob=struct.pack("<BH",65,bits)+data
        record=struct.pack("<Bffi",2,1.0,1.0,len(blob)*8)+blob
        coverage=Coverage()
        rows=list(snapshots(bytes(4)+record,coverage,registry))
        self.assertEqual({},dict(coverage.failures))
        _,_,_,removed,changes=rows[0]
        self.assertEqual({-1543353028:(2,3),-20863083:(6,(87,3)),539187845:(8,ability)},removed[0][2])
        self.assertEqual([(95,4,30)],[change[:3] for change in changes])
        self.assertEqual((1,1,1),(coverage.snapshots,coverage.decoded,coverage.payloads))

    def test_removal_and_spawn(self):
        coverage=Coverage()
        rows=list(snapshots(bytes(4)+snapshot_record(48,1),coverage))
        _,tick,_,removed,changes=rows[0]
        self.assertEqual((48,[(87,3,{123:(1,1)})]),(tick,removed))
        self.assertEqual([(95,4,30)],[change[:3] for change in changes])
        self.assertEqual((1,1,1),(coverage.snapshots,coverage.decoded,coverage.payloads))

    def test_unknown_field_does_not_hide_next_snapshot(self):
        coverage=Coverage()
        rows=list(snapshots(bytes(4)+snapshot_record(47,253)+snapshot_record(48,1),coverage))
        self.assertEqual([48],[row[1] for row in rows])
        self.assertEqual(1,coverage.failures["unknown removal value type 253"])
        self.assertEqual(47,coverage.first_failed_ticks["unknown removal value type 253"])

    def test_truncated_envelope_is_rejected(self):
        with self.assertRaisesRegex(ValueError,"record length"):
            list(snapshots(bytes(4)+snapshot_record(48,1)[:-1]))


if __name__=="__main__":
    unittest.main()
