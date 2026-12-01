"""rz configuration: one rz.toml, environment overrides RZ_DATA / RZ_PORT / RZ_CONFIG. No path is hard-coded here:
without a config file and without RZ_DATA there is no data dir and every caller fails closed (ConfigError)."""
import os
import tomllib
from dataclasses import dataclass, field

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_CONFIG = os.path.join(HERE, "rz.toml")  # next to the source, ignored by git; rz.example.toml documents it
MAX_CONFIG_BYTES = 256 * 1024
KNOWN = {"data_dir", "port", "repo_main", "modules", "dry_run", "tick_seconds", "state_file",
         "baseline_tolerance_mb", "ram_catalog", "ram_guard_config", "ram_armed", "ram_leak_handles",
         "ram_pool_alarm_mb", "telegram_armed",
         "telegram_min_edit_s", "telegram_outbox_ttl_s", "costi_root", "costi_prices", "cloud_alarm_usd",
         "prezzi", "launch_script", "launch_armed", "launch_max_active", "launch_min_free_mb",
         "usage_stale_min", "usage_min_days", "usage_min_weekly_resets", "usage_log_max_kb"}
PRICE_KEYS = ("input", "cache_read", "cache_write_5m", "cache_write_1h", "output", "thinking")


class ConfigError(Exception):
    pass


@dataclass
class Config:
    data_dir: str
    port: int
    repo_main: str = ""
    modules: list = field(default_factory=list)
    dry_run: bool = True
    tick_seconds: float = 30.0
    state_file: str = ""
    source: str = ""
    baseline_tolerance_mb: int = 300
    ram_catalog: str = ""
    ram_guard_config: str = ""
    ram_armed: bool = False
    ram_leak_handles: int = 100000
    ram_pool_alarm_mb: int = 3000
    telegram_armed: bool = False
    telegram_min_edit_s: float = 5.0
    telegram_outbox_ttl_s: float = 86400.0
    costi_root: str = ""
    costi_prices: str = ""
    cloud_alarm_usd: float = 200.0
    prezzi: dict = field(default_factory=dict)  # USD per million tokens per model (panel estimates)
    launch_script: str = ""
    launch_armed: bool = False
    launch_max_active: int = 1
    launch_min_free_mb: int = 2048
    usage_stale_min: int = 10
    usage_min_days: int = 7
    usage_min_weekly_resets: int = 2
    usage_log_max_kb: int = 1024

    @property
    def token_file(self):
        return os.path.join(self.data_dir, "token")

    @property
    def log_file(self):
        return os.path.join(self.data_dir, "rz.log")


def _read_toml(path, explicit):
    if not os.path.exists(path):
        if explicit:
            raise ConfigError("config file not found: %s" % path)
        return {}
    try:
        if os.path.getsize(path) > MAX_CONFIG_BYTES:
            raise ConfigError("config file too large: %s" % path)
        with open(path, "rb") as f:
            raw = f.read()
        if raw.startswith(b"\xef\xbb\xbf"):
            raw = raw[3:]
        return tomllib.loads(raw.decode("utf-8"))
    except ConfigError:
        raise
    except (OSError, UnicodeDecodeError, tomllib.TOMLDecodeError) as e:
        raise ConfigError("config unreadable (%s): %s" % (path, e)) from None


def _port(value, what):
    if isinstance(value, bool):
        raise ConfigError("config: %s must be an integer 1024..65535" % what)
    try:
        p = int(str(value).strip()) if isinstance(value, str) else value
    except ValueError:
        raise ConfigError("config: %s must be an integer 1024..65535" % what) from None
    if not isinstance(p, int) or not 1024 <= p <= 65535:
        raise ConfigError("config: %s must be an integer 1024..65535" % what)
    return p


def _number(value, what, lo, hi):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not lo <= value <= hi:
        raise ConfigError("config: %s must be a number %s..%s" % (what, lo, hi))
    return float(value)


def load(path=None, environ=None):
    env = os.environ if environ is None else environ
    explicit = path is not None or bool(env.get("RZ_CONFIG"))
    path = path or env.get("RZ_CONFIG") or DEFAULT_CONFIG
    raw = _read_toml(path, explicit)
    unknown = sorted(set(raw) - KNOWN)
    if unknown:
        raise ConfigError("config: unknown keys %s" % ", ".join(unknown))

    data_dir = env.get("RZ_DATA") or raw.get("data_dir")
    if not isinstance(data_dir, str) or not data_dir.strip() or "\x00" in data_dir:
        raise ConfigError("config: data_dir not set (rz.toml data_dir or RZ_DATA)")
    data_dir = os.path.abspath(data_dir)

    if env.get("RZ_PORT"):
        port = _port(env["RZ_PORT"], "RZ_PORT")
    elif "port" in raw:
        port = _port(raw["port"], "port")
    else:
        raise ConfigError("config: port not set (rz.toml port or RZ_PORT)")

    modules = raw.get("modules", [])
    if not isinstance(modules, list) or not all(isinstance(m, str) and m.isidentifier() for m in modules):
        raise ConfigError("config: modules must be a list of module names")
    if len(set(modules)) != len(modules):
        raise ConfigError("config: duplicate module names")

    dry_run = raw.get("dry_run", True)
    if not isinstance(dry_run, bool):
        raise ConfigError("config: dry_run must be true or false")

    tick = raw.get("tick_seconds", 30)
    if isinstance(tick, bool) or not isinstance(tick, (int, float)) or not 0.1 <= tick <= 3600:
        raise ConfigError("config: tick_seconds must be a number 0.1..3600")

    tol = raw.get("baseline_tolerance_mb", 300)
    if isinstance(tol, bool) or not isinstance(tol, int) or not 0 <= tol <= 65536:
        raise ConfigError("config: baseline_tolerance_mb must be an integer 0..65536")
    armed = raw.get("ram_armed", False)
    if not isinstance(armed, bool):
        raise ConfigError("config: ram_armed must be true or false")

    tg_armed = raw.get("telegram_armed", False)
    if not isinstance(tg_armed, bool):
        raise ConfigError("config: telegram_armed must be true or false")
    min_edit = _number(raw.get("telegram_min_edit_s", 5.0), "telegram_min_edit_s", 0, 3600)
    outbox_ttl = _number(raw.get("telegram_outbox_ttl_s", 86400), "telegram_outbox_ttl_s", 60, 30 * 86400)
    alarm = _number(raw.get("cloud_alarm_usd", 200.0), "cloud_alarm_usd", 0, 10 ** 7)

    prezzi = raw.get("prezzi", {})
    if not isinstance(prezzi, dict) or not all(
            isinstance(m, str) and isinstance(p, dict) and set(p) <= set(PRICE_KEYS) and all(
                isinstance(v, (int, float)) and not isinstance(v, bool) and 0 <= v < 1e6 for v in p.values())
            for m, p in prezzi.items()):
        raise ConfigError("config: [prezzi.<model>] must hold numbers >= 0 for %s" % ", ".join(PRICE_KEYS))
    launch_armed = raw.get("launch_armed", False)
    if not isinstance(launch_armed, bool):
        raise ConfigError("config: launch_armed must be true or false")
    max_active = raw.get("launch_max_active", 1)
    if isinstance(max_active, bool) or not isinstance(max_active, int) or not 1 <= max_active <= 16:
        raise ConfigError("config: launch_max_active must be an integer 1..16")
    min_free = raw.get("launch_min_free_mb", 2048)
    if isinstance(min_free, bool) or not isinstance(min_free, int) or not 0 <= min_free <= 1048576:
        raise ConfigError("config: launch_min_free_mb must be an integer 0..1048576")
    launch_script = raw.get("launch_script", "")
    usage_cfg = {}
    for key, default, lo, hi in (("ram_leak_handles", 100000, 10000, 10000000), ("ram_pool_alarm_mb", 3000, 500, 65536),
                                 ("usage_stale_min", 10, 1, 1440), ("usage_min_days", 7, 0, 365),
                                 ("usage_min_weekly_resets", 2, 0, 52), ("usage_log_max_kb", 1024, 1, 65536)):
        v = raw.get(key, default)
        if isinstance(v, bool) or not isinstance(v, int) or not lo <= v <= hi:
            raise ConfigError("config: %s must be an integer %d..%d" % (key, lo, hi))
        usage_cfg[key] = v

    repo_main = raw.get("repo_main", "")
    state_file = raw.get("state_file", "")
    ram_catalog = raw.get("ram_catalog", "")
    ram_guard_config = raw.get("ram_guard_config", "")
    costi_root = raw.get("costi_root", "")
    costi_prices = raw.get("costi_prices", "")
    for name, v in (("repo_main", repo_main), ("state_file", state_file), ("ram_catalog", ram_catalog),
                    ("ram_guard_config", ram_guard_config), ("costi_root", costi_root),
                    ("costi_prices", costi_prices), ("launch_script", launch_script)):
        if not isinstance(v, str) or "\x00" in v:
            raise ConfigError("config: %s must be a path string" % name)
    # RZ_DATA isolates everything (tests, dry runs): a state_file from rz.toml never leaks past it
    if state_file and not env.get("RZ_DATA"):
        state_file = os.path.abspath(state_file)
    else:
        state_file = os.path.join(data_dir, "STATO.json")

    return Config(data_dir=data_dir, port=port, repo_main=repo_main, modules=modules, dry_run=dry_run,
                  tick_seconds=float(tick), state_file=state_file, source=path, baseline_tolerance_mb=tol,
                  ram_catalog=ram_catalog, ram_guard_config=ram_guard_config, ram_armed=armed,
                  telegram_armed=tg_armed, telegram_min_edit_s=min_edit, telegram_outbox_ttl_s=outbox_ttl, costi_root=costi_root,
                  costi_prices=costi_prices, cloud_alarm_usd=alarm, prezzi=prezzi,
                  launch_script=launch_script, launch_armed=launch_armed, launch_max_active=max_active,
                  launch_min_free_mb=min_free, **usage_cfg)
