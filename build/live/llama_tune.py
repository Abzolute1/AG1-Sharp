"""Speed tuning for a local llama.cpp model that may never cost quality (owner's hard rule, 2026-12-04).

For a runtime folder, a model and a set of flags it starts llama-server on a spare loopback port (never 8080, the installed app's),
sends fixed prompts and records: prompt processing on a long prompt (cold, from the cache, and the cache plus a new turn), decode on a
long answer (greedy and at the model's own sampling), time to first token, graphics and system memory, load time, and a fingerprint of
temperature-0 output with a fixed seed. Every result is one JSON line in the results file.

The hard rule, testable: a variant may differ from its sweep's base only in flags that cannot change what the model computes (ALLOWED).
Anything else is refused before the server starts, except the quality runs a sweep names (f16 cache: a quality gain, reported apart and
never kept as a speed setting). A run whose fingerprint differs from the same build's base is flagged; the first differing token is
shown with both runs' top-two probabilities there, so rounding noise at a near tie can be told from a real change.

Usage:  python -I build/live/llama_tune.py SWEEP.json [--only LABEL ...] [--out results.jsonl]
        (a sweep file names the runtime, the model, its parts' sizes and SHA-256, the base flags and the variants; see build/live/tune/)
It starts and stops only its own server, by its process id, and writes nothing but the results file and the server logs beside it.
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import hashlib
import json
import os
import random
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.request

# Flags that only move work or memory, or check guesses against the whole model: they cannot change what is computed (rounding aside).
ALLOWED = {
    "-b", "--batch-size", "-ub", "--ubatch-size", "-t", "--threads", "-tb", "--threads-batch",
    "-ngl", "--n-gpu-layers", "--gpu-layers", "-ncmoe", "--n-cpu-moe", "-cmoe", "--cpu-moe", "-ot", "--override-tensor",
    "--moe-cache-mib", "--moe-cache-cpu-share", "-lm", "--load-mode", "-lzm", "--lazy-mode", "--mlock", "--no-mmap", "--mmap",
    "--prio", "--prio-batch", "--poll", "--poll-batch", "-C", "--cpu-mask", "-Cr", "--cpu-range", "--cpu-strict",
    "-Cb", "--cpu-mask-batch", "-Crb", "--cpu-range-batch", "--cpu-strict-batch", "--numa", "--fit", "-fit",
    "-kvu", "--kv-unified", "-no-kvu", "--no-kv-unified", "--swa-full", "-cram", "--cache-ram", "-ctxcp", "--ctx-checkpoints",
    "--swa-checkpoints", "-cms", "--checkpoint-min-step", "--cache-idle-slots", "--no-cache-idle-slots", "--cache-prompt",
    "--mmproj-offload", "--no-mmproj-offload", "--threads-http", "--spec-type", "--spec-draft-n-max", "--spec-draft-n-min",
    "--spec-draft-p-min", "--draft-p-min", "--spec-draft-p-split", "--draft-p-split", "--spec-draft-sampling",
    "--spec-draft-backend-sampling", "--no-spec-draft-backend-sampling", "--spec-draft-n-ubatch", "-ctkd", "--cache-type-k-draft",
    "-ctvd", "--cache-type-v-draft", "-ngld", "--spec-draft-ngl", "--n-gpu-layers-draft", "-td", "--threads-draft",
    "-tbd", "--threads-batch-draft", "-otd", "--override-tensor-draft", "--no-host", "--direct-io", "-dio",
}
CONTEXT = {"-c", "--ctx-size"}          # allowed when never below the floor
CACHE = {"-ctk", "--cache-type-k", "-ctv", "--cache-type-v"}  # allowed only as the base's own type; f16 only as a quality run
CONTEXT_FLOOR = 90_000
INSTALLED_PORT = 8080


def parse_flags(text):
    """A flag string as an ordered list of (flag, value or None)."""
    words, pairs = text.split(), []
    for index, word in enumerate(words):
        if word.startswith("-") and not _number(word):
            value = words[index + 1] if index + 1 < len(words) and (not words[index + 1].startswith("-") or _number(words[index + 1])) else None
            pairs.append((word, value))
    return pairs


def _number(word):
    try:
        float(word)
        return True
    except ValueError:
        return False


def apply(base, changes):
    """The base flags with a variant's changes: a value sets the flag, "" makes it bare, null removes it; new flags go last."""
    result = [list(pair) for pair in base]
    for flag, value in changes.items():
        found = [pair for pair in result if pair[0] == flag]
        if value is None:
            result = [pair for pair in result if pair[0] != flag]
        elif found:
            found[0][1] = value or None
        else:
            result.append([flag, value or None])
    return [tuple(pair) for pair in result]


def judge(base, variant, quality):
    """Why the variant breaks the hard rule, or None. A quality run may change the cache type to f16 only."""
    before, after = dict(base), dict(variant)
    for flag in sorted(set(before) | set(after)):
        if before.get(flag, "<absent>") == after.get(flag, "<absent>") and (flag in before) == (flag in after):
            continue
        if flag in ALLOWED:
            continue
        if flag in CONTEXT and int(after.get(flag) or 0) >= CONTEXT_FLOOR:
            continue
        if flag in CACHE and quality and after.get(flag) == "f16":
            continue
        return f"{flag} {after.get(flag, '(removed)')} may change what the model computes"
    return None


def get(url, timeout=10):
    with urllib.request.urlopen(url, timeout=timeout) as answer:
        return json.loads(answer.read())


def post(url, body, timeout=1800):
    request = urllib.request.Request(url, json.dumps(body).encode(), {"content-type": "application/json"})
    with urllib.request.urlopen(request, timeout=timeout) as answer:
        return json.loads(answer.read())


def first_token_seconds(url, body):
    """Wall time from sending a streamed completion to its first chunk with text."""
    request = urllib.request.Request(url, json.dumps(dict(body, stream=True)).encode(), {"content-type": "application/json"})
    started = time.perf_counter()
    with urllib.request.urlopen(request, timeout=1800) as answer:
        for line in answer:
            if line.startswith(b"data: ") and b'"content"' in line and b'"content":""' not in line:
                return time.perf_counter() - started
    return None


class Counters(ctypes.Structure):
    _fields_ = [("cb", wt.DWORD), ("PageFaultCount", wt.DWORD)] + [(name, ctypes.c_size_t) for name in (
        "PeakWorkingSetSize", "WorkingSetSize", "QuotaPeakPagedPoolUsage", "QuotaPagedPoolUsage", "QuotaPeakNonPagedPoolUsage",
        "QuotaNonPagedPoolUsage", "PagefileUsage", "PeakPagefileUsage", "PrivateUsage")]


def process_memory(pid):
    """The server's working set, its peak, and its private bytes, in MiB."""
    handle = ctypes.windll.kernel32.OpenProcess(0x1000 | 0x0010, False, pid)
    if not handle:
        return None
    try:
        counters = Counters()
        counters.cb = ctypes.sizeof(Counters)
        if not ctypes.windll.psapi.GetProcessMemoryInfo(handle, ctypes.byref(counters), counters.cb):
            return None
        mib = 1 << 20
        return {"working_set": counters.WorkingSetSize // mib, "peak_working_set": counters.PeakWorkingSetSize // mib, "private": counters.PrivateUsage // mib}
    finally:
        ctypes.windll.kernel32.CloseHandle(handle)


def gpu_used_mib():
    try:
        text = subprocess.run(["nvidia-smi", "--query-gpu=memory.used,memory.total", "--format=csv,noheader,nounits"], capture_output=True, text=True, timeout=20, stdin=subprocess.DEVNULL).stdout
        used, total = (int(part) for part in text.splitlines()[0].split(","))
        return used, total
    except (OSError, ValueError, IndexError, subprocess.SubprocessError):
        return None, None


def port_free(port):
    with socket.socket() as probe:
        return probe.connect_ex(("127.0.0.1", port)) != 0


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for block in iter(lambda: stream.read(1 << 24), b""):
            digest.update(block)
    return digest.hexdigest()


def check_files(expect):
    """Every expected file at its size and checksum; a list of problems."""
    problems = []
    for path, (size, digest) in expect.items():
        if not os.path.exists(path):
            problems.append(f"{path} is missing")
        elif size is not None and os.path.getsize(path) != size:
            problems.append(f"{path} is {os.path.getsize(path)} bytes, expected {size} (still downloading?)")
        elif digest and sha256(path) != digest:
            problems.append(f"{path} has the wrong SHA-256")
    return problems


def long_text(seed=20261204, lines=6000):
    """A fixed, varied, code-like text (the same on every run and build), long enough for any prompt length used here."""
    rng = random.Random(seed)
    words = ["index", "buffer", "session", "token", "folder", "answer", "budget", "window", "record", "layer", "expert", "cache", "slot",
             "prompt", "batch", "thread", "model", "event", "journal", "policy", "egress", "grant", "verify", "receipt", "schema"]
    out = []
    for number in range(lines):
        a, b, c = rng.sample(words, 3)
        out.append(f"def {a}_{b}_{number}({c}, limit={rng.randint(1, 9999)}):\n    return [{c}.{a}(x) for x in range({rng.randint(2, 99)}) if x % {rng.randint(2, 7)}]\n")
    return "".join(out)


FINGERPRINT_PROMPTS = [
    "Write a Python function that merges two sorted lists into one sorted list, then explain its complexity in two sentences.\n",
    "A train leaves at 09:40 and arrives at 13:15 after one stop of 12 minutes. How long was it moving? Show the steps.\n",
    "Summarise in five bullet points why a write-ahead journal makes a program's state recoverable after a crash.\n",
]


def fingerprint(base_url, probes):
    """Temperature 0, fixed seed: per prompt the generated token ids, their SHA-256, and the top-two probabilities at each step."""
    result = []
    for prompt in FINGERPRINT_PROMPTS:
        answer = post(base_url + "/completion", {"prompt": prompt, "n_predict": 192, "temperature": 0.0, "seed": 42, "cache_prompt": False,
                                                 "n_probs": probes, "return_tokens": True})
        tokens = answer.get("tokens") or [step.get("id") for step in answer.get("completion_probabilities", [])]
        tops = []
        for step in answer.get("completion_probabilities", []):
            top = step.get("top_probs") or step.get("top_logprobs") or []
            tops.append([[entry.get("id"), entry.get("prob", entry.get("logprob"))] for entry in top[:2]])
        result.append({"sha256": hashlib.sha256(json.dumps(tokens).encode()).hexdigest(), "tokens": tokens, "tops": tops, "text": answer.get("content", "")[:400]})
    return result


def explain(base, run):
    """For each prompt: same, or where the runs part and whether the base was at a near tie there (rounding) or not (a real change)."""
    verdicts = []
    for number, (one, two) in enumerate(zip(base, run)):
        if one["sha256"] == two["sha256"]:
            verdicts.append({"prompt": number, "same": True})
            continue
        at = next((i for i, (x, y) in enumerate(zip(one["tokens"], two["tokens"])) if x != y), min(len(one["tokens"]), len(two["tokens"])))
        margins = []
        for tops in (one["tops"], two["tops"]):
            if at < len(tops) and len(tops[at]) == 2 and None not in (tops[at][0][1], tops[at][1][1]):
                margins.append(abs(tops[at][0][1] - tops[at][1][1]))
        tie = bool(margins) and min(margins) < 0.02
        verdicts.append({"prompt": number, "same": False, "first_difference": at, "top_two_margin": margins,
                         "verdict": "rounding noise at a near tie (check the text below)" if tie else "REAL CHANGE: do not keep"})
    return verdicts


def measure(base_url, pid, pp_tokens, decode_tokens, sampling):
    """The speed numbers of one running server."""
    text = long_text()
    ids = post(base_url + "/tokenize", {"content": text})["tokens"]
    if len(ids) < pp_tokens + 600:
        raise RuntimeError(f"the fixed text gives only {len(ids)} tokens; lower --pp-tokens")
    prompt, turn = ids[:pp_tokens], ids[pp_tokens:pp_tokens + 512]
    numbers = {}
    cold = post(base_url + "/completion", {"prompt": prompt, "n_predict": 1, "cache_prompt": False, "temperature": 0.0})["timings"]
    numbers["pp_cold"] = {"tokens": cold["prompt_n"], "per_second": round(cold["prompt_per_second"], 1)}
    post(base_url + "/completion", {"prompt": prompt, "n_predict": 1, "cache_prompt": True, "temperature": 0.0})
    started = time.perf_counter()
    cached = post(base_url + "/completion", {"prompt": prompt, "n_predict": 1, "cache_prompt": True, "temperature": 0.0})["timings"]
    numbers["pp_cached"] = {"tokens_processed": cached["prompt_n"], "seconds": round(time.perf_counter() - started, 3)}
    numbers["ttft_cached_plus_new_turn"] = round(first_token_seconds(base_url + "/completion", {"prompt": prompt + turn, "n_predict": 8, "cache_prompt": True, "temperature": 0.0}) or -1, 3)
    numbers["ttft_short_cold"] = round(first_token_seconds(base_url + "/completion", {"prompt": FINGERPRINT_PROMPTS[0], "n_predict": 8, "cache_prompt": False, "temperature": 0.0}) or -1, 3)
    for name, body in (("decode_greedy", {"temperature": 0.0}), ("decode_model_sampling", dict(sampling, seed=7))):
        timings = post(base_url + "/completion", dict(body, prompt=FINGERPRINT_PROMPTS[1], n_predict=decode_tokens, ignore_eos=True, cache_prompt=False))["timings"]
        numbers[name] = {"tokens": timings["predicted_n"], "per_second": round(timings["predicted_per_second"], 2),
                         "draft": timings.get("draft_n"), "draft_accepted": timings.get("draft_n_accepted")}
    numbers["memory_after"] = process_memory(pid)
    return numbers


def run_one(sweep, label, flags, quality, out_dir, port):
    runtime, server = sweep["runtime"], os.path.join(sweep["runtime"], "llama-server.exe")
    version = subprocess.run([server, "--version"], capture_output=True, text=True, timeout=60, stdin=subprocess.DEVNULL, env=child_env(sweep))
    build = (version.stdout + version.stderr).strip().splitlines()[0] if (version.stdout + version.stderr).strip() else "unknown"
    args = [server, "--model", sweep["model"]] + (["--mmproj", sweep["mmproj"]] if sweep.get("mmproj") else [])
    args += ["--alias", "tune", "--host", "127.0.0.1", "--port", str(port), "--jinja", "--no-webui", "--parallel", "1", "--metrics"]
    for flag, value in flags:
        args += [flag] + ([value] if value is not None else [])
    gpu_before, gpu_total = gpu_used_mib()
    log_path = os.path.join(out_dir, f"server-{label}.log")
    record = {"label": label, "build": build, "runtime": runtime, "model": sweep["model"], "flags": flags, "quality_run": quality,
              "time": time.strftime("%Y-%m-%dT%H:%M:%S"), "gpu_mib_before": gpu_before, "gpu_mib_total": gpu_total}
    with open(log_path, "wb") as log:
        server_process = subprocess.Popen(args, stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT, env=child_env(sweep))
        try:
            base_url, started = f"http://127.0.0.1:{port}", time.perf_counter()
            while True:
                if server_process.poll() is not None:
                    raise RuntimeError(f"the server stopped while loading (exit {server_process.returncode}); see {log_path}")
                try:
                    if get(base_url + "/health", 5).get("status") == "ok":
                        break
                except (urllib.error.URLError, OSError, ValueError):
                    pass
                if time.perf_counter() - started > sweep.get("load_timeout_s", 900):
                    raise RuntimeError("the server did not load in time")
                time.sleep(2)
            record["load_seconds"] = round(time.perf_counter() - started, 1)
            record["gpu_mib_loaded"], _ = gpu_used_mib()
            record["memory_loaded"] = process_memory(server_process.pid)
            record["props_n_ctx"] = get(base_url + "/props").get("default_generation_settings", {}).get("n_ctx")
            record["fingerprint"] = fingerprint(base_url, 2)
            record.update(measure(base_url, server_process.pid, sweep.get("pp_tokens", 16384), sweep.get("decode_tokens", 768), sweep["sampling"]))
            record["gpu_mib_peak_after_runs"], _ = gpu_used_mib()
        except (RuntimeError, urllib.error.URLError, OSError, KeyError, ValueError) as failed:
            record["error"] = str(failed)
        finally:
            server_process.terminate()
            try:
                server_process.wait(30)
            except subprocess.TimeoutExpired:
                server_process.kill()
    return record


def child_env(sweep):
    """The server's environment: CUDA libraries from an extra folder first when the build has none of its own."""
    env = dict(os.environ)
    if sweep.get("cuda_dlls"):
        env["PATH"] = sweep["cuda_dlls"] + os.pathsep + env.get("PATH", "")
    return env


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("sweep")
    parser.add_argument("--only", nargs="*")
    parser.add_argument("--out")
    parser.add_argument("--port", type=int, default=8091)
    options = parser.parse_args()
    with open(options.sweep, encoding="utf-8") as stream:
        sweep = json.load(stream)
    if options.port == INSTALLED_PORT or not port_free(options.port):
        sys.exit(f"port {options.port} is the installed app's or in use; choose another with --port")
    problems = check_files({path: tuple(spec) for path, spec in sweep.get("expect", {}).items()})
    if problems:
        sys.exit("not ready:\n  " + "\n  ".join(problems))
    # Results and server logs go outside the repository, beside the runtimes: Documents\llama.cpp\tune-results.
    out = options.out or os.path.join(os.path.expanduser("~"), "Documents", "llama.cpp", "tune-results", os.path.splitext(os.path.basename(options.sweep))[0] + ".jsonl")
    os.makedirs(os.path.dirname(out), exist_ok=True)
    base = parse_flags(sweep["base"])
    if int(dict(base).get("--ctx-size") or dict(base).get("-c") or 0) < CONTEXT_FLOOR:
        sys.exit(f"the base context is below {CONTEXT_FLOOR}: the hard rule forbids it")
    baseline = None
    for variant in [{"label": "base", "set": {}}] + sweep.get("variants", []):
        if options.only and variant["label"] not in options.only and variant["label"] != "base":
            continue
        flags = apply(base, variant.get("set", {}))
        quality = bool(variant.get("quality_run"))
        refusal = judge(base, flags, quality)
        if refusal:
            print(f"[{variant['label']}] refused by the hard rule: {refusal}", flush=True)
            continue
        print(f"[{variant['label']}] {' '.join(f + (' ' + v if v else '') for f, v in flags)}", flush=True)
        # A variant may name another runtime (the same flags on another build); its fingerprint is then compared but never flagged.
        record = run_one(dict(sweep, **variant.get("override", {})), variant["label"], flags, quality, os.path.dirname(out), options.port)
        if baseline is None and "error" not in record:
            baseline = record
        elif baseline is not None and "fingerprint" in record:
            record["same_build_as_base"] = record["build"] == baseline["build"]
            record["fingerprint_check"] = explain(baseline["fingerprint"], record["fingerprint"])
            record["flagged"] = record["same_build_as_base"] and any(not check["same"] for check in record["fingerprint_check"])
        with open(out, "a", encoding="utf-8") as stream:
            stream.write(json.dumps(record) + "\n")
        summary = {key: record.get(key) for key in ("load_seconds", "pp_cold", "pp_cached", "ttft_cached_plus_new_turn", "decode_greedy", "decode_model_sampling", "gpu_mib_loaded", "memory_loaded", "flagged", "error")}
        print(f"[{variant['label']}] {json.dumps(summary)}", flush=True)
    print(f"results: {out}")


if __name__ == "__main__":
    main()
