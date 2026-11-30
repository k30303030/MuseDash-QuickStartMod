"""Bounded, read-only checks of the verified Muse Dash 6.9.0 native build.
Not a substitute for in-game testing. Needs pefile and capstone only for analysis.
"""
import hashlib
import json
import struct
import subprocess
import sys
from pathlib import Path
import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_64

root = Path(sys.argv[1])
raw = Path(sys.argv[2]).read_bytes()
methods = json.loads(raw.decode('utf-16' if raw.startswith((b'\xff\xfe', b'\xfe\xff')) else 'utf-8-sig'))
source = (Path(__file__).resolve().parents[1] / 'src/Core/GameBuildPolicy.cs').read_text(encoding='utf-8')
count = 0

def check(name, condition):
    global count
    assert condition, name
    count += 1
    print('PASS', name)

for relative_path, constant in (
    ('GameAssembly.dll', 'NativeHash'),
    ('MuseDash_Data/il2cpp_data/Metadata/global-metadata.dat', 'MetadataHash'),
    ('UnityPlayer.dll', 'PlayerHash'),
    ('version.dll', 'BootstrapHash'),
    ('MelonLoader/net6/MelonLoader.dll', 'LoaderHash'),
):
    path = root / relative_path
    with path.open('rb') as f:
        digest = hashlib.file_digest(f, 'sha256').hexdigest().upper()
    check(path.name + ' SHA-256 matches adapter', f'const string {constant} = "{digest}";' in source)
pe = pefile.PE(str(root / 'GameAssembly.dll'))
check('native assembly uses Windows x64 machine type', pe.FILE_HEADER.Machine == 0x8664)
base = pe.OPTIONAL_HEADER.ImageBase
cs = Cs(CS_ARCH_X86, CS_MODE_64)
cs.detail = True

def method(signature):
    found = [m for m in methods if m['name'] == signature]
    assert len(found) == 1, signature
    return found[0]['attributes']

def instructions(signature):
    a = method(signature)
    rva = int(a['RVA'], 16)
    return list(cs.disasm(pe.get_data(rva, int(a['Length'], 16)), base + rva))

def calls(signature, target):
    destination = base + int(method(target)['RVA'], 16)
    return sum(i.mnemonic in ('call', 'jmp') and len(i.operands) == 1
               and i.operands[0].type == 2 and i.operands[0].imm == destination
               for i in instructions(signature))

ui = 'System.Void Assets.Scripts.UI.Panels.PnlBattle::GameStart()'
core = 'System.Void FormulaBase.StageBattleComponent::GameStart()'
callback = 'System.Void Assets.Scripts.UI.Panels.PnlBattle::<GameStart>b__49_0()'
delay = 'DG.Tweening.Sequence Assets.Scripts.PeroTools.Commons.DOTweenUtils::Delay(System.Action,System.Single)'
ui_instructions = instructions(ui)
delay_destination = base + int(method(delay)['RVA'], 16)
delay_calls = [index for index, instruction in enumerate(ui_instructions)
               if instruction.mnemonic in ('call', 'jmp') and len(instruction.operands) == 1
               and instruction.operands[0].type == 2 and instruction.operands[0].imm == delay_destination]
check('UI start creates exactly two dedicated delay sequences', len(delay_calls) == 2)
def stores_sequence_after(call_index, offset):
    return any(instruction.mnemonic == 'lea' and any(operand.type == 3 and operand.mem.disp == offset
               for operand in instruction.operands) for instruction in ui_instructions[call_index + 1:call_index + 5])
check('first UI delay is song sequence slot 0x90', stores_sequence_after(delay_calls[0], 0x90))
check('second UI delay is girl sequence slot 0x88', stores_sequence_after(delay_calls[1], 0x88))
check('original UI callback starts native battle', calls(callback, core) == 1)
check('native chart/audio decimal delay is distinct', calls(core, 'UnityEngine.Coroutine Assets.Scripts.PeroTools.Managers.CoroutineManager::Delay(System.Action,System.Decimal)') == 1)

pause = instructions('System.Void FormulaBase.StageBattleComponent::Pause(System.Boolean)')
def stores(offset, value):
    return any(i.mnemonic == 'mov' and len(i.operands) == 2 and i.operands[0].type == 3
               and i.operands[0].mem.disp == offset and i.operands[1].type == 2
               and i.operands[1].imm == value for i in pause)
check('Pause clears isInGame', stores(0x50, 0))
check('Pause sets isPause', stores(0x28, 1))

enable = 'System.Void Pnl321::OnEnable()'
check('countdown schedules its own float delay', calls(enable, 'UnityEngine.Coroutine Assets.Scripts.PeroTools.Managers.CoroutineManager::Delay(System.Action,System.Single,System.Boolean)') == 1)
constants = []
for i in instructions(enable):
    if i.mnemonic != 'movss': continue
    for o in i.operands:
        if o.type == 3 and i.reg_name(o.mem.base) == 'rip':
            constants.append(struct.unpack('<f', pe.get_data(i.address + i.size + o.mem.disp - base, 4))[0])
check('countdown constant is three seconds', 3.0 in constants)
check('countdown callback invokes native resume', calls('System.Void Pnl321::Resume()', 'System.Void FormulaBase.StageBattleComponent::Resume(System.Boolean)') == 1)
ready = 'System.Void Assets.Scripts.UI.GameMain.PnlReadyToggle::OnStageStart(System.Object,System.Object,System.Object[])'
check('Ready selects component through a hookable call (not inlined)',
      calls(ready, 'System.Void Assets.Scripts.UI.GameMain.PnlReadyToggle::SetCurReadyComp()') == 1)
check('Ready voice is played inline exactly once in OnStageStart',
      calls(ready, 'UnityEngine.AudioSource Assets.Scripts.PeroTools.Managers.AudioManager::PlayOneShot(UnityEngine.AudioClip,System.Single,System.Action)') == 1)
ready_instructions = instructions(ready)
check('Ready reads the clip from the panel before playing',
      any(i.mnemonic == 'mov' and len(i.operands) == 2 and i.operands[1].type == 3
              and i.operands[1].mem.disp == 0x30 and i.reg_name(i.operands[1].mem.base) == 'rbx'
              for i in ready_instructions))

finished = 'System.Boolean Assets.Scripts.GameCore.Managers.AbstractGirlManager/<ComeOutFinished>d__54::MoveNext()'
after = 'System.Boolean Assets.Scripts.GameCore.Managers.AbstractGirlManager/<AfterComeOut>d__55::MoveNext()'
def float_literals(signature):
    result = []
    for i in instructions(signature):
        if i.mnemonic != 'movss': continue
        for operand in i.operands:
            if operand.type == 3 and i.reg_name(operand.mem.base) == 'rip':
                result.append(struct.unpack('<f', pe.get_data(i.address + i.size + operand.mem.disp - base, 4))[0])
    return result
check('character completion coroutine waits three seconds', 3.0 in float_literals(finished))
check('character activation coroutine has a short 0.1-second wait',
      any(abs(v - 0.1) < 0.000001 for v in float_literals(after)))
check('character completion releases isCommingOut at offset 0xA0',
      any(i.mnemonic == 'mov' and len(i.operands) == 2 and i.operands[0].type == 3
              and i.operands[0].mem.disp == 0xA0 and i.operands[1].type == 2
              and i.operands[1].imm == 0 for i in instructions(finished)))
check('character activation reads girl at offset 0x90',
      any(i.mnemonic == 'mov' and len(i.operands) == 2 and i.operands[1].type == 3
              and i.operands[1].mem.disp == 0x90 for i in instructions(after)))
scene_getter = instructions('UnityEngine.GameObject GameLogic.GameMusicScene::get_scene()')
registry_getter = instructions('System.Collections.Generic.Dictionary`2<System.Int32,Assets.Scripts.UI.GameMain.SceneSubControl> GameLogic.GameMusicScene::get_SceneSubCtrls()')
def reads_field(code, offset):
    return any(i.mnemonic == 'mov' and len(i.operands) == 2 and i.operands[1].type == 3
               and i.operands[1].mem.disp == offset and i.reg_name(i.operands[1].mem.base) == 'rcx'
               for i in code)
check('scene getter returns last initialized prefab field, not an active-scene lookup', reads_field(scene_getter, 0xA0))
check('SceneSubCtrls getter returns native scene registry', reads_field(registry_getter, 0xC0))
init_scene = 'System.Void GameLogic.GameMusicScene::InitSceneObject(System.String,System.Boolean)'
check('scene initialization invokes control Init before registry use',
      calls(init_scene, 'System.Void Assets.Scripts.UI.GameMain.SceneSubControl::Init()') == 1)
# Resolve third-party signatures from the already generated Cpp2IL metadata, rather
# than treating analysis RVAs as the runtime patch API.
inspector = Path(__file__).resolve().parent / 'Inspect/bin/Release/net8.0/Inspect.dll'
dummy = root / 'MelonLoader/Dependencies/Il2CppAssemblyGenerator/Cpp2IL/cpp2il_out'
for assembly in ('DOTween.dll', 'spine-unity.dll', 'UnityEngine.CoreModule.dll'):
    methods.extend(json.loads(subprocess.check_output(
        ['dotnet', str(inspector), str(dummy / assembly), '--map'], encoding='utf-8-sig')))

elfin = 'System.Void ElfinCreate::OnBattleStart(System.Object,System.Object,System.Object[])'
sequence = 'DG.Tweening.Sequence DG.Tweening.DOTween::Sequence()'
interval = 'DG.Tweening.Sequence DG.Tweening.TweenSettingsExtensions::AppendInterval(DG.Tweening.Sequence,System.Single)'
append_callback = 'DG.Tweening.Sequence DG.Tweening.TweenSettingsExtensions::AppendCallback(DG.Tweening.Sequence,DG.Tweening.TweenCallback)'
code = instructions(elfin)
def destination(i):
    return i.operands[0].imm - base if i.mnemonic in ('call', 'jmp') and len(i.operands) == 1 and i.operands[0].type == 2 else None
seq_rva, interval_rva, callback_rva = (int(method(s)['RVA'], 16) for s in (sequence, interval, append_callback))
construction = [i for i in code if destination(i) in (seq_rva, interval_rva, callback_rva)]
check('elfin constructs exactly Sequence/Interval/Callback/Interval/Callback in order',
      [destination(i) for i in construction] == [seq_rva, interval_rva, callback_rva, interval_rva, callback_rva])
check('elfin construction contains 2.5 seconds followed by 0.05 seconds',
      len(float_literals(elfin)) == 2 and abs(float_literals(elfin)[0] - 2.5) < 1e-6 and
      abs(float_literals(elfin)[1] - 0.05) < 1e-6)
interval_calls = [i for i in construction if destination(i) == interval_rva]
first_setup = code[code.index(interval_calls[0])-4:code.index(interval_calls[0])]
second_setup = code[code.index(interval_calls[1])-3:code.index(interval_calls[1])]
check('both elfin intervals use the same native sequence register',
      all(any(i.mnemonic == 'mov' and i.op_str == operands for i in first_setup)
          for operands in ('rcx, rax', 'rdi, rax')) and
      any(i.mnemonic == 'mov' and i.op_str == 'rcx, rdi' for i in second_setup))
check('elfin preserves native pause registration before constructing its sequence',
      calls(elfin, 'System.Void Assets.Scripts.Database.DBScene::AddPause(Assets.Scripts.GameCore.Interface.IPause)') == 1)
activate = 'System.Void ElfinCreate::<OnBattleStart>b__4_0()'
visible = 'System.Void ElfinCreate::<OnBattleStart>b__4_1()'
check('elfin activation callback only reads its object and activates it',
      reads_field(instructions(activate), 0x18) and calls(activate, 'System.Void UnityEngine.GameObject::SetActive(System.Boolean)') == 1 and
      any(i.mnemonic == 'mov' and i.op_str == 'dl, 1' for i in instructions(activate)))
check('elfin display callback only reads renderer and enables it',
      reads_field(instructions(visible), 0x20) and calls(visible, 'System.Void UnityEngine.Renderer::set_enabled(System.Boolean)') == 1 and
      any(i.mnemonic == 'mov' and i.op_str == 'dl, 1' for i in instructions(visible)))
reg = 'Assets.Scripts.PeroTools.Managers.EventManager/EventTrigger Assets.Scripts.PeroTools.Managers.EventManager::RegEvent(System.String,System.Object)'
remove = 'System.Void Assets.Scripts.PeroTools.Managers.EventManager/EventTrigger::remove_trigger(Assets.Scripts.PeroTools.Managers.EventManager/EventTrigger/TriggerHandler)'
check('elfin PreWarm registers its native event and OnBattleStart unregisters it',
      calls('System.Void ElfinCreate::PreWarm(System.Int32)', reg) == 1 and calls(elfin, remove) == 1)
metadata = (root / 'MuseDash_Data/il2cpp_data/Metadata/global-metadata.dat').read_bytes()
header = struct.unpack_from('<66I', metadata)
literal, usage, event_slot = 2520, 85304, 0x3CB5998
length, offset = struct.unpack_from('<II', metadata, header[2] + literal * 8)
check(f'registered literal {literal} is Battle/OnStageStart',
      metadata[header[4]+offset:header[4]+offset+length] == b'Battle/OnStageStart')
check(f'metadata usage destination {usage} identifies literal {literal}',
      any(struct.unpack_from('<II', metadata, o) == (usage, (5 << 29) | literal)
          for o in range(header[48], header[48] + header[49], 8)))

def passes_event(signature, target):
    target_rva = int(method(target)['RVA'], 16)
    native_code = instructions(signature)
    return any(i.mnemonic == 'mov' and len(i.operands) == 2 and i.operands[0].type == 1 and
               i.reg_name(i.operands[0].reg) == 'rdx' and i.operands[1].type == 3 and
               i.reg_name(i.operands[1].mem.base) == 'rip' and
               i.address + i.size + i.operands[1].mem.disp - base == event_slot and
               any(destination(next_i) == target_rva for next_i in native_code[j+1:j+6])
               for j, i in enumerate(native_code))

check('elfin and battle UI pass the same stage event to RegEvent',
      all(passes_event(s, reg) for s in ('System.Void ElfinCreate::PreWarm(System.Int32)', elfin,
          'System.Void Assets.Scripts.UI.Panels.PnlBattle::PnlBattleUIInit()')))
invoke = 'System.Void Assets.Scripts.PeroTools.Managers.EventManager::Invoke(System.String,System.Object[])'
check('character activation publishes the same stage event through native Invoke', passes_event(after, invoke))
apply = 'System.Boolean Spine.Unity.SkeletonMecanim/MecanimTranslator::ApplyAnimation(Spine.Skeleton,UnityEngine.AnimatorClipInfo,UnityEngine.AnimatorStateInfo,System.Int32,System.Single,Spine.MixBlend,System.Boolean)'
spine_apply = 'System.Void Spine.Animation::Apply(Spine.Skeleton,System.Single,System.Single,System.Boolean,Spine.ExposedList`1<Spine.Event>,System.Single,Spine.MixBlend,Spine.MixDirection)'
apply_code = instructions(apply)
apply_call = next(j for j, i in enumerate(apply_code) if destination(i) == int(method(spine_apply)['RVA'], 16))
check('native Mecanim applies Spine animation with null events argument',
      any(i.mnemonic == 'xor' and i.op_str == 'r15d, r15d' for i in apply_code[:apply_call]) and
      any(i.mnemonic == 'mov' and i.op_str == 'qword ptr [rsp + 0x28], r15' for i in apply_code[apply_call-10:apply_call]))
print(f'\n{count}/{count} native static checks passed; runtime behaviour NOT tested.')
