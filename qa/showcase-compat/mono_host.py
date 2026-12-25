"""Run a local probe in the game's embedded Mono, without starting Unity."""
import ctypes as c
import os
import sys
from pathlib import Path


def run():
    if len(sys.argv) < 3:
        raise SystemExit('Usage: "python.exe" -I -B "mono_host.py" "game-root" "probe.exe" [args]')
    root, probe = map(lambda p: Path(p).resolve(strict=True), sys.argv[1:3])
    managed = root / "Probably Stolen_Data" / "Managed"
    runtime = root / "MonoBleedingEdge" / "EmbedRuntime"
    config = root / "MonoBleedingEdge" / "etc"
    if not probe.is_file() or not (managed / "mscorlib.dll").is_file():
        raise SystemExit("Missing probe or managed runtime")
    if Path.cwd() == root or root in Path.cwd().parents:
        raise SystemExit("Use a separate working directory")
    os.environ["TMP"] = os.environ["TEMP"] = str(Path.cwd())
    c.windll.kernel32.SetErrorMode(0x8003)
    dll_dir = os.add_dll_directory(str(runtime))
    mono = c.CDLL(str(runtime / "mono-2.0-bdwgc.dll"))
    charp, ptr, i32 = c.c_char_p, c.c_void_p, c.c_int

    def api(name, restype, *types):
        method = getattr(mono, name)
        method.argtypes, method.restype = types, restype
        return method

    def utf8(p):
        return str(p).encode("utf-8")

    api("mono_set_dirs", None, charp, charp)(utf8(managed), utf8(config))
    api("mono_set_assemblies_path", None, charp)(utf8(managed))
    api("mono_config_parse", None, charp)(None)
    domain = api("mono_jit_init_version", ptr, charp, charp)(b"OfflineProbe", b"v4.0.30319")
    if not domain:
        raise SystemExit("mono_jit_init_version failed")
    try:
        assembly = api("mono_domain_assembly_open", ptr, ptr, charp)(domain, utf8(probe))
        if not assembly:
            raise SystemExit("mono_domain_assembly_open failed")
        args = [utf8(probe), *map(utf8, sys.argv[3:])]
        argv = (charp * (len(args) + 1))(*args, None)
        return api("mono_jit_exec", i32, ptr, ptr, i32, c.POINTER(charp))(domain, assembly, len(args), argv)
    finally:
        api("mono_jit_cleanup", None, ptr)(domain)
        dll_dir.close()


if __name__ == "__main__":
    sys.exit(run())
