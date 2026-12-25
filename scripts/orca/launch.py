"""Orca, with its debug log written line by line: by default a phrase waits in a buffer for the next ones."""
import builtins
import runpy
import sys

_open = builtins.open


def by_line(file, mode="r", buffering=-1, *args, **kwargs):
    if str(file).endswith("orca.log") and "b" not in mode:
        buffering = 1
    return _open(file, mode, buffering, *args, **kwargs)


builtins.open = by_line
sys.argv = ["/usr/bin/orca"] + sys.argv[1:]
runpy.run_path("/usr/bin/orca", run_name="__main__")
