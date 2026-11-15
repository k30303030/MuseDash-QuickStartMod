"""Read-only validation of the 6.8.0 hit marker assets; analysis only, requires UnityPy."""
import pathlib
import struct
import sys
import zlib
import UnityPy

root = pathlib.Path(sys.argv[1]) / 'MuseDash_Data/StreamingAssets/aa/StandaloneWindows64'
env = UnityPy.load(str(next(root.glob('gamescene_common_assets_all*'))))
objects = {o.path_id: o for o in env.objects}
controller = objects[-8728854442091332501].read_typetree()
assert controller['m_Name'] == 'HitPoints'
assert 'Base Layer.standby' in dict(controller['m_TOS']).values()
for clip_id in (7589073666700285925, 4924167174015762834):
    clip = objects[clip_id].read_typetree()
    assert not clip['m_Events']
    assert clip['m_MuscleClip']['m_StopTime'] == 5.0
    bindings = clip['m_ClipBindingConstant']['genericBindings']
    paths = ['HitPointRoad/HitPointRoadOut', 'HitPointAir/HitPointAirOut',
             'HitPointRoad/HitPointRoadIn', 'HitPointAir/HitPointAirIn']
    assert {zlib.crc32(p.encode()) for p in paths} <= {b['path'] for b in bindings}
    raw = clip['m_MuscleClip']['m_Clip']['data']['m_StreamedClip']['data']
    data = struct.pack('<' + 'I' * len(raw), *raw)
    offset = 0
    frames = {}
    while offset < len(data):
        time, count = struct.unpack_from('<fI', data, offset)
        offset += 8
        values = {}
        for _ in range(count):
            index, _, _, _, value = struct.unpack_from('<I4f', data, offset)
            offset += 20
            values[index] = value
        frames[time] = values
    assert all(frames[4.5][i] == 0 for i in range(12, 16))
    assert all(frames[5.0][i] > 0 for i in range(12, 16))
    print('PASS', clip['m_Name'], 'two-track alpha=0 through 4.5s; visible at 5s; no events')
for clip_id in (-8700494547459285072, -1955930724470696671):
    clip = objects[clip_id].read_typetree()
    assert not clip['m_Events']
    assert all(d['m_Start'] > 0 for d in clip['m_MuscleClip']['m_ValueArrayDelta'][12:])
    print('PASS', clip['m_Name'], 'authored visible alpha; no events')
print('Hit marker resource checks passed; runtime visibility still needs in-game verification.')
