"""Launch the lab client and SKYNET with one Windows AppContainer identity and no network capabilities."""
import ctypes as c
from ctypes import wintypes as w
import os
import json
from pathlib import Path
import subprocess
import sys
import time
import uuid

lab = Path(__file__).resolve().parent
kernel = c.WinDLL('kernel32', use_last_error=True)
env = c.WinDLL('userenv', use_last_error=True)
adv = c.WinDLL('advapi32', use_last_error=True)
ptr = c.c_void_p
size = c.c_size_t

class Startup(c.Structure):
    _fields_ = [('cb', w.DWORD), ('reserved', w.LPWSTR), ('desktop', w.LPWSTR),
                ('title', w.LPWSTR), *[(name,w.DWORD) for name in
                ('x','y','width','height','cols','rows','fill','flags')],
                ('show',w.WORD),('reserved2_size',w.WORD),('reserved2',ptr),
                ('stdin',w.HANDLE),('stdout',w.HANDLE),('stderr',w.HANDLE)]

class StartupEx(c.Structure):
    _fields_ = [('si',Startup),('attributes',ptr)]

class ProcessInfo(c.Structure):
    _fields_ = [('process',w.HANDLE),('thread',w.HANDLE),('pid',w.DWORD),('tid',w.DWORD)]

class SecurityCapabilities(c.Structure):
    _fields_ = [('sid',ptr),('capabilities',ptr),('count',w.DWORD),('reserved',w.DWORD)]

def require(result):
    if not result:
        raise c.WinError(c.get_last_error())

class ArenaLoadTimeout(RuntimeError):
    pass


def run(arena=None):
    offline = '--play-training' in sys.argv
    vesper = offline and '--vesper' in sys.argv
    if vesper:
        tuning = json.loads((lab.parents[1]/'outputs'/'Vesper.json').read_text(encoding='utf-8-sig'))
        fields = set('MoveSpeed ChimeDamage ChimeRange ChimeCooldown StepDistance StepCooldown EchoSeconds RecallDamage ResonanceSeconds KnellDamage KnellRange'.split())
        if set(tuning) != fields or not all(type(n) in (int,float) and 0 < n <= 1000 for n in tuning.values()):
            raise ValueError('Vesper.json must include all eleven settings as positive numbers up to 1000.')
    elif offline:
        from training_ability import resolve_ability
        cast = resolve_ability(lab.parents[1]/'outputs')
        potion = resolve_ability(lab.parents[1]/'outputs', 'HealingPotion.json',
                                 ('HealAmount','Radius','Range','Speed'))
    name = 'BattleriteTrainingLab.' + uuid.uuid4().hex[:12]
    sid = ptr()
    create = env.CreateAppContainerProfile
    create.argtypes = [w.LPCWSTR,w.LPCWSTR,w.LPCWSTR,ptr,w.DWORD,c.POINTER(ptr)]
    hr = create(name, name, 'Isolated local Training test', None, 0, c.byref(sid))
    if hr != 0:
        raise OSError(f'CreateAppContainerProfile HRESULT {hr & 0xffffffff:08x}')
    sid_string = w.LPWSTR()
    started = []
    grants = []
    attribute = None
    try:
        require(adv.ConvertSidToStringSidW(sid,c.byref(sid_string)))
        rule = '*' + sid_string.value
        client = lab/'client'
        server = lab/'skynet'/'Battlerite Server Emulator'/'bin'/'Debug'
        logs = arena or lab/'offline-runs'/time.strftime('%Y%m%d-%H%M%S')
        logs.mkdir(parents=True,exist_ok=arena is not None)
        print('run', logs, flush=True)
        folders = [(client,'RX'),(logs,'M')]
        if arena is None:
            folders.append((server,'RX'))
        for folder, rights in folders:
            subprocess.run(['icacls',str(folder),'/grant',f'{rule}:(OI)(CI)({rights})','/Q'],check=True)
            grants.append(folder)
        caps = SecurityCapabilities(sid,None,0,0)
        bytes_needed=size()
        init=kernel.InitializeProcThreadAttributeList
        init.argtypes=[ptr,w.DWORD,w.DWORD,c.POINTER(size)]
        init(None,1,0,c.byref(bytes_needed))
        buffer=c.create_string_buffer(bytes_needed.value)
        require(init(buffer,1,0,c.byref(bytes_needed)))
        attribute=c.cast(buffer,ptr)
        update=kernel.UpdateProcThreadAttribute
        update.argtypes=[ptr,w.DWORD,size,ptr,size,ptr,ptr]
        require(update(attribute,0,0x00020009,c.byref(caps),c.sizeof(caps),None,None))
        launch=kernel.CreateProcessW
        launch.argtypes=[w.LPCWSTR,w.LPWSTR,ptr,ptr,w.BOOL,w.DWORD,ptr,w.LPCWSTR,
                         c.POINTER(StartupEx),c.POINTER(ProcessInfo)]
        def start(exe, args):
            si=StartupEx()
            si.si.cb=c.sizeof(si)
            pi=ProcessInfo()
            cmd=c.create_unicode_buffer(subprocess.list2cmdline([str(exe),*map(str,args)]))
            require(launch(str(exe),cmd,None,None,False,0x00080000,None,str(exe.parent),c.byref(si),c.byref(pi)))
            kernel.CloseHandle(w.HANDLE(pi.thread))
            started.append((exe.name,w.HANDLE(pi.process),pi.pid))
            print('started',exe.name,pi.pid,flush=True)
        if vesper:
            (logs/'vesper.json').write_text(json.dumps(tuning),encoding='utf-8')
        elif offline:
            (logs/'ability.json').write_text(json.dumps(cast),encoding='utf-8')
            (logs/'potion.json').write_text(json.dumps(potion),encoding='utf-8')
        server_args = ['--offline-training',client,logs/'server.log'] if offline else ['--local-match-test',logs/'server.log']
        if arena is None:
            start(server/'[SKYNET] Battlerite Server Emulator.exe',server_args)
            time.sleep(2)
        if offline:
            deadline = time.monotonic() + 28
            while not (logs/'server.log').exists():
                if kernel.WaitForSingleObject(started[0][1],0)==0 or time.monotonic()>deadline:
                    raise RuntimeError("The local Training server could not start. Close any earlier Training window and retry.")
                time.sleep(0.25)
        args = ['-trainingRun',logs] if offline or arena is not None else sys.argv[1:]
        start(client/'Battlerite.exe',['-logfile',logs/'client.log','-screen-fullscreen','0','-screen-width','960','-screen-height','720',*args])
        started_at = time.monotonic()
        waiting_for_arena=arena is not None
        while offline or arena is not None or time.monotonic()-started_at < 32:
            time.sleep(2)
            if (offline or arena is not None) and (logs/'stop').is_file():
                break
            if kernel.WaitForSingleObject(started[-1][1],0)==0:
                break
            if waiting_for_arena:
                waiting_for_arena=(logs/'controls.ndjson').stat().st_size==0
                if waiting_for_arena and time.monotonic()-started_at>120:
                    raise ArenaLoadTimeout("The game did not finish loading champion selection in two minutes.")
        for exe, handle, pid in started:
            code=w.DWORD()
            require(kernel.GetExitCodeProcess(handle,c.byref(code)))
            print('process status',exe,pid,hex(code.value),flush=True)
    finally:
        for _, handle, _ in reversed(started):
            if kernel.WaitForSingleObject(handle,0)==258:
                kernel.TerminateProcess(handle,0)
                kernel.WaitForSingleObject(handle,5000)
            kernel.CloseHandle(handle)
        if attribute:
            kernel.DeleteProcThreadAttributeList(attribute)
        for folder in reversed(grants):
            subprocess.run(['icacls',str(folder),'/remove:g',rule,'/Q'],check=False)
        if sid_string:
            kernel.LocalFree(c.cast(sid_string,ptr))
        adv.FreeSid(sid)
        hr=env.DeleteAppContainerProfile(w.LPCWSTR(name))
        print('removed test profile',hr==0,flush=True)
if __name__=='__main__':
    if '--play-training' in sys.argv:
        create_mutex = kernel.CreateMutexW
        create_mutex.argtypes = [ptr, w.BOOL, w.LPCWSTR]
        create_mutex.restype = w.HANDLE
        mutex = create_mutex(None, False, 'Local\\BattleriteOfflineTrainingLab')
        require(mutex)
        already_open = c.get_last_error() == 183
        try:
            if already_open:
                print('Offline Training is already open.')
            else:
                run()
        finally:
            kernel.CloseHandle(mutex)
    else:
        run()
