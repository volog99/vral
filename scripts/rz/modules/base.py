"""Common interface of the rz modules (stato, lancio, ram, pulizia, gate, costi, liveness, telegram, pannello, auto)."""
from dataclasses import dataclass, field


@dataclass
class Event:
    module: str
    kind: str
    task: str = ""
    data: dict = field(default_factory=dict)


@dataclass
class Context:
    """What a module sees on each tick. Modules never write STATO.json themselves: they call ctx.update(fn)."""
    config: object
    read_state: object      # () -> dict
    update_state: object    # (fn) -> dict, the daemon's single writer
    dry_run: bool = True
    log: object = None
    paused: bool = False    # mirrored by the daemon on pause/resume (the gate refuses merge/close while paused)


class Module:
    name = "base"

    def tick(self, ctx):
        """Periodic work; returns a list of Event. Must not block for long."""
        return []

    def handle(self, cmd, args):
        """Module command `rz <name>.<cmd>`; returns a JSON-able dict."""
        raise NotImplementedError("module %s has no command %s" % (self.name, cmd))
