"""Read-only checks of installed elfin controllers and Unity entrance clip events.
Analysis only: requires the existing UnityPy installation. Spine .skel is binary;
its event dispatch semantics are checked in verify_native.py instead of claiming
that these files contain no events.
"""
import pathlib
import re
import sys
import UnityPy

root = pathlib.Path(sys.argv[1]) / 'MuseDash_Data/StreamingAssets/aa/StandaloneWindows64'
source = (pathlib.Path(__file__).resolve().parents[1] / 'src/InstantReadyGo/ElfinIntro.cs').read_text()
expected = set(re.findall(r'"(elfin_\w+_Controller)"', source))
seen = set()
clips = 0
bindings = set()
for bundle in sorted(root.glob('elfin_*_assets_all*.bundle')):
    env = UnityPy.load(str(bundle))
    for obj in env.objects:
        if obj.type.name == 'Animator':
            tree = obj.read_typetree()
            animator = obj.read()
            controller_ptr = animator.m_Controller
            if controller_ptr.m_PathID == 0:
                continue
            controller_name = controller_ptr.deref().read_typetree()['m_Name']
            if controller_name in expected:
                go = animator.m_GameObject.deref().read()
                components = [c.component.deref() for c in go.m_Component]
                assert any(c.type.name == 'MonoBehaviour' and 'skeletonDataAsset' in c.read_typetree()
                           for c in components), (controller_name, 'no co-located skeleton')
                bindings.add(controller_name)
        elif obj.type.name == 'AnimatorController':
            tree = obj.read_typetree()
            name = tree['m_Name']
            if name not in expected:
                continue
            states = set(dict(tree['m_TOS']).values())
            assert 'Base Layer.standby' in states, name
            seen.add(name)
            print('PASS', name, 'authored standby; entrance=', 'Base Layer.in' in states)
        elif obj.type.name == 'AnimationClip':
            tree = obj.read_typetree()
            if tree['m_Name'] == 'in':
                assert not tree['m_Events'], (bundle.name, 'entrance AnimationEvent')
                clips += 1
assert seen == expected, ('missing controllers', expected - seen)
assert bindings == expected, ('missing skeleton/Animator binding', expected - bindings)
assert clips > 0
print(f'{len(bindings)} verified controllers have Animator and skeleton on the same object (may be a child).')
print(f'{len(seen)} verified controllers; {clips} Unity entrance clips without AnimationEvent.')
print('Spine files are binary; no claim that .skel contains no events. Runtime visibility/skills NOT tested.')
