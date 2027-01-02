# Cuetra's Python runner, script contract version 1.
#
# Cuetra starts this with "python -I -u -c <this file>" for every Run Python step. It talks to
# Cuetra in JSON lines: the first line in is the job (code, variables, simulated, recipe name);
# every line out is one message. The recipe's code runs with two names ready to use:
#
#   args     the run's variables, like a dict. Changing it changes the recipe's variables.
#   cuetra   log(text), say(text), step(kind, **settings), stop(), get(name), set(name, value),
#            simulated, recipe, version.
#
# print() goes to Activity. input() gets nothing. Messages out:
#   {"op": "start"}  once, when the code has compiled: Stop after counts from here
#   {"op": "print", "stream": "out" or "err", "text": ...}
#   {"op": "log", "text": ...}
#   {"op": "step", "id": n, "kind": ..., "args": {...}, "vars": {changed}}  then one reply line in:
#       {"id": n, "ok": true or false, "error": ..., "stop": bool, "vars": {changed}}
#   {"op": "done", "vars": {changed}, "stop": bool}
#   {"op": "error", "line": n or null, "message": ...}

import io
import json
import sys
import traceback

# -I makes Python ignore PYTHONIOENCODING, so set UTF-8 here: names like Zoë must arrive intact.
sys.stdin.reconfigure(encoding="utf-8")
sys.stdout.reconfigure(encoding="utf-8")
_out = sys.stdout
_in = sys.stdin


def _send(message):
    _out.write(json.dumps(message, ensure_ascii=False) + "\n")
    _out.flush()


def _plain(value):
    if value is None or isinstance(value, (str, bool, int, float)):
        return value
    return str(value)


class _Lines(io.TextIOBase):
    def __init__(self, stream):
        self._stream = stream
        self._buffer = ""

    def writable(self):
        return True

    def write(self, text):
        self._buffer += text
        while "\n" in self._buffer:
            line, self._buffer = self._buffer.split("\n", 1)
            _send({"op": "print", "stream": self._stream, "text": line})
        return len(text)

    def flush(self):
        if self._buffer:
            _send({"op": "print", "stream": self._stream, "text": self._buffer})
            self._buffer = ""


class StopRecipe(Exception):
    """Raised by cuetra.stop(): ends the recipe here, like the Stop step."""


class StepFailed(Exception):
    """A Cuetra step called from the code failed. The message says why."""


class _Args(dict):
    def __init__(self, values, changed):
        super().__init__(values)
        self._changed = changed

    def __setitem__(self, name, value):
        value = _plain(value)
        super().__setitem__(name, value)
        self._changed[name] = value

    def __delitem__(self, name):
        super().__delitem__(name)
        self._changed[name] = None


class _Cuetra:
    version = 1

    def __init__(self, job):
        self._changed = {}
        self.args = _Args(job.get("vars") or {}, self._changed)
        self.simulated = bool(job.get("simulated"))
        self.recipe = job.get("recipe") or ""
        self._next = 0

    def get(self, name, default=None):
        return self.args.get(name, default)

    def set(self, name, value):
        self.args[name] = value

    def log(self, text):
        _send({"op": "log", "text": str(text)})

    def say(self, text):
        self.step("chat.send", text=str(text))

    def step(self, kind, **settings):
        self._next += 1
        sys.stdout.flush()
        sys.stderr.flush()
        values = {}
        for key, value in settings.items():
            if value is None:
                continue
            values[key] = str(value).lower() if isinstance(value, bool) else str(value)
        _send({"op": "step", "id": self._next, "kind": str(kind), "args": values, "vars": self._take()})
        reply = json.loads(_in.readline() or "{}")
        for key, value in (reply.get("vars") or {}).items():
            dict.__setitem__(self.args, key, value)
        if not reply.get("ok"):
            raise StepFailed(reply.get("error") or "the step failed")
        if reply.get("stop"):
            raise StopRecipe()

    def stop(self):
        raise StopRecipe()

    def _take(self):
        changed = dict(self._changed)
        self._changed.clear()
        return changed


def _main():
    job = json.loads(_in.readline())
    cuetra = _Cuetra(job)
    sys.stdout = _Lines("out")
    sys.stderr = _Lines("err")
    sys.stdin = io.StringIO("")
    scope = {"__name__": "__cuetra__", "cuetra": cuetra, "args": cuetra.args,
             "StopRecipe": StopRecipe, "StepFailed": StepFailed}
    stopped = False
    try:
        code = compile(job.get("code") or "", "<recipe>", "exec")
        _send({"op": "start"})  # compiled: Stop after counts from here
        exec(code, scope)
    except StopRecipe:
        stopped = True
    except SyntaxError as e:
        _send({"op": "error", "line": e.lineno, "message": "SyntaxError: " + str(e.msg)})
        return
    except SystemExit as e:
        if e.code not in (None, 0):
            sys.stdout.flush()
            sys.stderr.flush()
            _send({"op": "error", "line": None, "message": "The code called exit(" + str(e.code) + ")."})
            return
    except BaseException as e:
        sys.stdout.flush()
        sys.stderr.flush()
        frames = [f for f in traceback.extract_tb(e.__traceback__) if f.filename == "<recipe>"]
        line = frames[-1].lineno if frames else None
        text = str(e)
        _send({"op": "error", "line": line, "message": type(e).__name__ + (": " + text if text else "")})
        return
    sys.stdout.flush()
    sys.stderr.flush()
    _send({"op": "done", "vars": cuetra._take(), "stop": stopped})


_main()
