'use strict';

// AG1 Sharp: loaded into every Node process a contained tool host starts (NODE_OPTIONS=--require), and never outside one.
//
// libuv before 1.53.0 names the pipes it gives a child \\?\pipe\uv\<n>-<pid>. Inside an AppContainer Windows refuses any
// pipe name outside \\.\pipe\LOCAL\ with ERROR_ACCESS_DENIED, which libuv's uv__pipe_server takes for a name collision and
// retries forever: spawnSync, execSync, spawn, exec, fork and node --test spin at full CPU before the child exists, and their
// own timeouts never fire (libuv 2cadaa4, "win: fix unique named pipes to work inside Windows AppContainer", in 1.53.0).
//
// For such a Node, and only once a probe has shown that this node.exe cannot start a piped child here:
//  - spawnSync, execSync and execFileSync give the child files in place of pipes and return what they would have returned;
//  - spawn, exec and execFile (and so node --test) give the child files for its output and hand the caller streams that read
//    them while it runs and end once it and every process that inherited them have let go (2026-12-10); a piped input is
//    collected and given as a file when the child starts (see throughFilesLater);
//  - what still needs a real pipe fails at once with an error carrying the marker below: an IPC channel (fork, stdio 'ipc'),
//    a pipe beyond fd 2, a detached child with pipes, and input written to a child that has already started.
// Each refusal is also appended to the file AG1S_NODE_REFUSALS names, which the tool host gives each command and reads after it,
// so that it knows of a refusal that the command's output does not show.
// A Node with libuv 1.53.0 or later, or one the probe passes, is left exactly as it is.
(function ag1sNodeSandbox() {
  if (process.env.AG1S_NODE_PROBE === '1') {
    return;
  }

  const childProcess = require('child_process');
  const fs = require('fs');
  const os = require('os');
  const path = require('path');
  const { Readable, Writable } = require('stream');

  const MARKER = 'ag1s-sandbox-pipe';
  const REFUSALS = 'AG1S_NODE_REFUSALS';
  const PROBE = "const r=require('child_process').spawnSync(process.execPath,['-e','process.stdout.write(\"1\")'],{encoding:'utf8'});process.exit(r.stdout==='1'?0:3)";
  const PROBE_LIMIT_MS = 3000;
  const MAX_BUFFER = 1024 * 1024;
  const UV_ENOBUFS = -4060;
  const ACCESS_VIOLATION = 0xC0000005;
  const STALE_MS = 24 * 60 * 60 * 1000;
  // libuv's UV_FS_O_EXLOCK on Windows (not exported by Node): opens with no sharing, and fails with EBUSY while any other
  // handle to the file is open, a descendant's included.
  const EXCLUSIVE = 0x10000000;
  const CHUNK = 64 * 1024;
  const POLL_FIRST_MS = 1;
  const POLL_MOST_MS = 50;

  const original = {
    spawnSync: childProcess.spawnSync,
    execSync: childProcess.execSync,
    execFileSync: childProcess.execFileSync,
    spawn: childProcess.ChildProcess.prototype.spawn,
    kill: childProcess.ChildProcess.prototype.kill,
  };

  let verdict;

  // Whether this node.exe can give a child a pipe here: libuv 1.53.0 or later can; for an older one a child of this Node
  // tries, with no pipe of its own, and is stopped at the limit when it spins. Kept per file in the sandbox's temporary
  // folder, keyed by the file's path, size and time.
  function pipesWork() {
    if (verdict === undefined) {
      verdict = decide();
    }

    return verdict;
  }

  function decide() {
    const [major, minor] = process.versions.uv.split('.').map(Number);
    if (major > 1 || (major === 1 && minor >= 53)) {
      return true;
    }

    let key = process.execPath;
    try {
      const file = fs.statSync(process.execPath);
      key = [process.execPath, file.size, Math.floor(file.mtimeMs)].join('|');
    } catch {
      // The path alone, then.
    }

    const cache = path.join(os.tmpdir(), 'ag1s-node-pipes-' + require('crypto').createHash('sha256').update(key).digest('hex').slice(0, 16) + '.txt');
    try {
      const saved = fs.readFileSync(cache, 'utf8');
      if (saved === 'yes' || saved === 'no') {
        return saved === 'yes';
      }
    } catch {
      // Not probed yet.
    }

    const probe = original.spawnSync(process.execPath, ['-e', PROBE], {
      stdio: 'ignore',
      timeout: PROBE_LIMIT_MS,
      windowsHide: true,
      env: { ...process.env, AG1S_NODE_PROBE: '1' },
    });
    const works = probe.status === 0;
    try {
      fs.writeFileSync(cache, works ? 'yes' : 'no');
    } catch {
      // Probed again next time.
    }

    return works;
  }

  function needsPipe(entry) {
    return entry === 'pipe' || entry === 'overlapped' || entry === 'ipc';
  }

  // The three standard entries and any more, as Node reads them: a string for all three, missing ones as pipes.
  function stdioOf(stdio) {
    const value = stdio == null ? 'pipe' : stdio;
    if (typeof value === 'string') {
      return [value, value, value];
    }

    if (!Array.isArray(value)) {
      return null;
    }

    const list = value.slice();
    while (list.length < 3) {
      list.push(undefined);
    }

    for (let index = 0; index < 3; index++) {
      if (list[index] == null) {
        list[index] = 'pipe';
      }
    }

    return list;
  }

  // Tells the tool host of a refusal by a file of its own, whatever the command does with its output.
  function record(kind) {
    const file = process.env[REFUSALS];
    if (!file) {
      return;
    }

    try {
      fs.appendFileSync(file, kind + '\n');
    } catch {
      // The command's output still carries the marker.
    }
  }

  function refused(what) {
    record('refused');
    const error = new Error(
      '[' + MARKER + '] This Node (libuv ' + process.versions.uv + ') cannot give a child process ' + what + ' in the AG1 sandbox '
      + '(with a pipe it would hang before the child started), so the call was stopped. Here a child\'s input and output go through files '
      + 'in place of pipes, which serves spawn, exec, execFile, their synchronous forms and node --test; an IPC channel (fork), a pipe beyond '
      + 'fd 2, a detached child with pipes and input written after the child started cannot be served.');
    error.code = 'ERR_AG1S_SANDBOX_PIPE';
    return error;
  }

  function lost() {
    record('lost');
    const error = new Error(
      '[' + MARKER + '] This Node (libuv ' + process.versions.uv + ') cannot give a child process a pipe in the AG1 sandbox, so the child ran '
      + 'with files in place of pipes, and it ended with 0xC0000005 (an access violation), which cmd.exe does here when its command redirects '
      + 'a stream while its output is a file. The child had run, but its exit code is lost, so no result is given.');
    error.code = 'ERR_AG1S_SANDBOX_PIPE';
    return error;
  }

  function bytesOf(input, encoding) {
    if (typeof input === 'string') {
      return Buffer.from(input, Buffer.isEncoding(encoding) ? encoding : 'utf8');
    }

    return Buffer.from(input.buffer, input.byteOffset, input.byteLength);
  }

  function enobufs(file, args) {
    const error = new Error('spawnSync ' + file + ' ENOBUFS');
    error.errno = UV_ENOBUFS;
    error.code = 'ENOBUFS';
    error.syscall = 'spawnSync ' + file;
    error.path = file;
    error.spawnargs = args;
    return error;
  }

  // A folder of a call whose Node was ended before its finally ran (a command stopped at its time limit) stays behind in the
  // session's sandbox TEMP. Once per process, the first time files are used, those untouched for a day are removed (a spawnSync
  // still running after a day would lose its output files; none is expected to).
  let swept = false;
  function sweep() {
    if (swept) {
      return;
    }

    swept = true;
    try {
      const before = Date.now() - STALE_MS;
      for (const name of fs.readdirSync(os.tmpdir())) {
        if (name.startsWith('ag1s-spawn-')) {
          const old = path.join(os.tmpdir(), name);
          try {
            if (fs.statSync(old).mtimeMs < before) {
              fs.rmSync(old, { recursive: true, force: true });
            }
          } catch {
            // Gone meanwhile, or still held.
          }
        }
      }
    } catch {
      // Nothing to sweep.
    }
  }

  function spawnFolder() {
    sweep();
    // The container's package directory can already be near MAX_PATH before
    // mkdtemp appends its suffix. Keep the same private location and name.
    const prefix = path.join(os.tmpdir(), 'ag1s-spawn-');
    return fs.mkdtempSync(path.toNamespacedPath(prefix));
  }

  // Runs the child with a file for every entry that would have been a pipe, then reads the files back into the result.
  function throughFiles(file, args, options, stdio) {
    const folder = spawnFolder();
    const descriptors = [];
    try {
      const encoding = options.encoding;
      const routed = stdio.map((entry, index) => {
        if (!needsPipe(entry)) {
          return entry;
        }

        const name = path.join(folder, String(index));
        if (index === 0) {
          fs.writeFileSync(name, options.input ? bytesOf(options.input, encoding) : Buffer.alloc(0));
          descriptors.push(fs.openSync(name, 'r'));
        } else {
          descriptors.push(fs.openSync(name, 'w+'));
        }

        return descriptors[descriptors.length - 1];
      });

      const passed = { ...options, stdio: routed };
      delete passed.input;
      const result = original.spawnSync(file, args, passed);
      for (const descriptor of descriptors.splice(0)) {
        fs.closeSync(descriptor);
      }

      // A child that never started (no such program, say): Node's own result has no output at all, and so does this one.
      if (result.output == null) {
        return result;
      }

      // cmd.exe given a file for its output by Node ends with an access violation in place of its exit code as soon as its
      // command redirects a stream (1>&2, 2>&1, >nul, >file; measured 2026-12-10, with every way of opening the files, one
      // handle for both, a file or no input, and in TEMP or the workspace). Its status is lost, so no result is given.
      if (result.status === ACCESS_VIOLATION) {
        throw lost();
      }

      const maxBuffer = options.maxBuffer === undefined ? MAX_BUFFER : options.maxBuffer;
      let over = false;
      // As Node's own: null for the child's input and for what was no pipe, what the child wrote for the rest.
      const output = stdio.map((entry, index) => {
        if (index === 0 || !needsPipe(entry)) {
          return null;
        }

        let bytes = fs.readFileSync(path.join(folder, String(index)));
        if (bytes.length > maxBuffer) {
          bytes = bytes.subarray(0, maxBuffer);
          over = true;
        }

        return encoding && encoding !== 'buffer' ? bytes.toString(encoding) : bytes;
      });

      result.output = output;
      result.stdout = output[1];
      result.stderr = output[2];
      if (over && !result.error) {
        result.error = enobufs(passed.shell ? (typeof passed.shell === 'string' ? passed.shell : process.env.ComSpec || 'cmd.exe') : file, args);
      }

      return result;
    } finally {
      for (const descriptor of descriptors) {
        try {
          fs.closeSync(descriptor);
        } catch {
          // Already closed.
        }
      }

      try {
        fs.rmSync(folder, { recursive: true, force: true });
      } catch {
        // Left in the sandbox's temporary folder.
      }
    }
  }

  function spawnSync(file, args, options) {
    let list = args;
    let given = options;
    if (!Array.isArray(args) && args != null && typeof args === 'object') {
      given = args;
      list = [];
    }

    const stdio = stdioOf(given == null ? undefined : given.stdio);
    const input = given == null ? undefined : given.input;
    const validInput = !input || typeof input === 'string' || ArrayBuffer.isView(input);
    if (stdio === null || stdio.includes('ipc') || !validInput || !stdio.some(needsPipe) || pipesWork()) {
      return original.spawnSync.apply(this, arguments);
    }

    return throughFiles(file, list == null ? [] : list, given == null ? {} : given, stdio);
  }

  function checkExecSyncError(ret, args, command) {
    let error;
    if (ret.error) {
      error = ret.error;
      Object.assign(error, ret);
    } else if (ret.status !== 0) {
      let message = 'Command failed: ' + (command || args.join(' '));
      if (ret.stderr && ret.stderr.length > 0) {
        message += '\n' + ret.stderr.toString();
      }

      error = Object.assign(new Error(message), ret);
    }

    return error;
  }

  function execSync(command, options) {
    const stdio = stdioOf(options == null ? undefined : options.stdio);
    if (stdio === null || !stdio.some(needsPipe) || pipesWork()) {
      return original.execSync.apply(this, arguments);
    }

    const opts = { ...options };
    opts.shell = typeof opts.shell === 'string' ? opts.shell : true;
    const inheritStderr = !opts.stdio;
    const ret = spawnSync(command, opts);
    if (inheritStderr && ret.stderr) {
      process.stderr.write(ret.stderr);
    }

    const error = checkExecSyncError(ret, undefined, command);
    if (error) {
      throw error;
    }

    return ret.stdout;
  }

  function execFileSync(file, args, options) {
    let list = args;
    let given = options;
    if (Array.isArray(args)) {
      list = args.slice();
    } else if (args != null && typeof args === 'object') {
      given = args;
      list = null;
    }

    if (list == null) {
      list = [];
    }

    const opts = given == null ? {} : given;
    const stdio = stdioOf(opts.stdio);
    if (stdio === null || !stdio.some(needsPipe) || typeof opts !== 'object' || pipesWork()) {
      return original.execFileSync.apply(this, arguments);
    }

    const inheritStderr = !opts.stdio;
    const ret = spawnSync(file, list, opts);
    if (inheritStderr && ret.stderr) {
      process.stderr.write(ret.stderr);
    }

    const error = checkExecSyncError(ret, [opts.argv0 || file, ...list]);
    if (error) {
      throw error;
    }

    return ret.stdout;
  }

  // What of a child's stdio no file can stand in for; null when files serve it.
  function unsupported(stdio, options) {
    if (stdio.includes('ipc')) {
      return 'an IPC channel';
    }

    if (stdio.slice(3).some(needsPipe)) {
      return 'a pipe beyond fd 2';
    }

    return options.detached ? 'a pipe when it is detached' : null;
  }

  // As Node's own: 'close' once the process has exited and every stream of it has closed.
  function maybeClose(child) {
    child._closesGot++;
    if (child._closesGot === child._closesNeeded) {
      child.emit('close', child.exitCode, child.signalCode);
    }
  }

  // A child's output, read from the file the child writes while it runs. It ends once the child has exited and the file can be
  // opened with no sharing, that is once no process holds it any more (a pipe ends when its last writer closes it), and all of
  // it has been read. Until the child starts nothing is read.
  class FileTail extends Readable {
    constructor(name) {
      super({ highWaterMark: CHUNK });
      this.name = name;
      this.fd = null;
      this.position = 0;
      this.started = false;
      this.exited = false;
      this.never = false;
      this.final = false;
      this.busy = false;
      this.wanted = false;
      this.timer = null;
      this.delay = POLL_FIRST_MS;
      this.refed = true;
    }

    begin() {
      this.started = true;
      this.pull();
    }

    // The child exited; never: it was never started, so there is nothing to read.
    childExited(never) {
      this.exited = true;
      this.never = this.never || never;
      if (this.timer !== null) {
        clearTimeout(this.timer);
        this.timer = null;
      }

      this.pull();
    }

    ref() {
      this.refed = true;
      return this;
    }

    unref() {
      this.refed = false;
      if (this.timer !== null) {
        this.timer.unref();
      }

      return this;
    }

    _read() {
      this.wanted = true;
      this.pull();
    }

    pull() {
      if (!this.wanted || this.busy || this.destroyed || this.timer !== null) {
        return;
      }

      if (this.never) {
        this.push(null);
        return;
      }

      if (!this.started) {
        return;
      }

      try {
        if (this.fd === null) {
          this.fd = fs.openSync(this.name, 'r');
        }
      } catch (error) {
        this.destroy(error);
        return;
      }

      this.busy = true;
      const buffer = Buffer.allocUnsafe(CHUNK);
      fs.read(this.fd, buffer, 0, CHUNK, this.position, (error, read) => {
        this.busy = false;
        if (this.destroyed) {
          this.release();
          return;
        }

        if (error) {
          this.destroy(error);
          return;
        }

        if (read > 0) {
          this.position += read;
          this.delay = POLL_FIRST_MS;
          this.wanted = this.push(buffer.subarray(0, read));
          this.pull();
          return;
        }

        if (this.final) {
          this.push(null);
          return;
        }

        if (this.exited && this.takeOver()) {
          this.pull();
          return;
        }

        this.timer = setTimeout(() => {
          this.timer = null;
          this.pull();
        }, this.delay);
        if (!this.refed) {
          this.timer.unref();
        }

        this.delay = Math.min(this.delay * 2, POLL_MOST_MS);
      });
    }

    // Opens the file with no sharing once every writer has closed it; what is read through that handle then is all there is.
    takeOver() {
      this.release();
      try {
        this.fd = fs.openSync(this.name, fs.constants.O_RDONLY | EXCLUSIVE);
        this.final = true;
        return true;
      } catch (error) {
        if (error.code === 'EBUSY') {
          return false;
        }

        this.never = true;
        return true;
      }
    }

    release() {
      if (this.fd !== null) {
        try {
          fs.closeSync(this.fd);
        } catch {
          // Already closed.
        }

        this.fd = null;
      }
    }

    _destroy(error, callback) {
      if (this.timer !== null) {
        clearTimeout(this.timer);
        this.timer = null;
      }

      if (!this.busy) {
        this.release();
      }

      callback(error);
    }
  }

  // A child's piped input, collected until the child starts and then given to it as a file. Input written after that cannot reach
  // the child, and fails with the marker.
  class FileInput extends Writable {
    constructor(control) {
      super();
      this.control = control;
      this.chunks = [];
      this.wrote = false;
    }

    _write(chunk, encoding, callback) {
      if (chunk.length === 0) {
        callback();
      } else if (this.control.waiting()) {
        this.chunks.push(chunk);
        this.wrote = true;
        this.control.written();
        callback();
      } else {
        callback(refused('input written after it started'));
      }
    }

    _final(callback) {
      this.control.start(false);
      callback();
    }

    collected() {
      return Buffer.concat(this.chunks);
    }
  }

  // Children whose input was written but not ended: the caller is most likely waiting for the child to answer that input, which
  // it cannot be given while it runs. Refused when no write and no end has come for QUIET_MS after the last write (a request
  // written at once to a service, a language server, esbuild under a dev server: the loop stays alive, so beforeExit never comes),
  // or sooner when nothing else is left for the process to wait for. 1000 ms: a caller that writes its input in parts ends it
  // within a turn or a few milliseconds of I/O; a second of silence is already an exchange, and short against any time limit.
  const QUIET_MS = 1000;
  const EXCHANGE = 'an exchange over its input (input written and not ended, and no more of it for 1000 ms or nothing else to '
    + 'wait for), so the child was never started';
  const waiting = new Set();
  let backstop = false;
  function watchForAnExchange(control) {
    waiting.add(control);
    if (!backstop) {
      backstop = true;
      process.on('beforeExit', () => {
        for (const stuck of [...waiting]) {
          stuck.refuse(refused(EXCHANGE));
        }
      });
    }
  }

  // Starts the child with a file for each of its standard streams that would have been a pipe. With a piped input the child is
  // started when the input is ended, or in the first turn of the event loop in which nothing was written to it (most callers,
  // node --test among them, never write it); reading child.pid, kill() and an abort start it at once with what was written.
  // Input written and not ended is refused after QUIET_MS without a write, or at beforeExit, and the child is never started.
  //
  // The difference that cannot be closed: a child whose piped input the caller never writes and never ends sees the end of its
  // input at once (an empty file), where a real pipe would stay open. A child that uses its open input as its reason to stay
  // alive (a watcher that quits when stdin closes) therefore ends early, with no marker and no note.
  function throughFilesLater(child, options, stdio) {
    const folder = spawnFolder();
    const routed = stdio.slice();
    const writers = [];
    const tails = [null, null, null];
    let state = 'waiting';
    let refed = true;
    let exited = false;
    let open = 0;

    function cleanUp() {
      for (const descriptor of writers.splice(0)) {
        try {
          fs.closeSync(descriptor);
        } catch {
          // Already closed.
        }
      }

      if (exited && open === 0) {
        try {
          fs.rmSync(folder, { recursive: true, force: true });
        } catch {
          // Still held by a process the child left behind; swept a day later.
        }
      }
    }

    for (let index = 1; index < 3; index++) {
      if (needsPipe(stdio[index])) {
        const name = path.join(folder, String(index));
        routed[index] = fs.openSync(name, 'w+');
        writers.push(routed[index]);
        const tail = new FileTail(name);
        tails[index] = tail;
        open++;
        child._closesNeeded++;
        tail.on('close', () => {
          open--;
          maybeClose(child);
          cleanUp();
        });
      }
    }

    let quiet = null;
    function stopQuiet() {
      if (quiet !== null) {
        clearTimeout(quiet);
        quiet = null;
      }
    }

    const control = {
      waiting: () => state === 'waiting',
      start,
      // Each write while the child waits gives the caller QUIET_MS more to write again or to end the input.
      written() {
        stopQuiet();
        quiet = setTimeout(() => {
          quiet = null;
          control.refuse(refused(EXCHANGE));
        }, QUIET_MS);
      },
      refuse(error) {
        if (state !== 'waiting') {
          return;
        }

        state = 'failed';
        stopQuiet();
        waiting.delete(control);
        fail(error);
      },
    };
    const input = needsPipe(stdio[0]) ? new FileInput(control) : null;

    function expose() {
      child.stdin = input;
      child.stdout = tails[1];
      child.stderr = tails[2];
      child.stdio = routed.map((entry, index) => (index === 0 ? input : index < 3 ? tails[index] : null));
    }

    // Ends what was handed out for a child that will never run, and reports it as Node reports a child that failed to start.
    function fail(error) {
      exited = true;
      for (const tail of tails) {
        if (tail !== null) {
          tail.childExited(true);
        }
      }

      cleanUp();
      process.nextTick(() => {
        for (const tail of tails) {
          if (tail !== null && tail.readable) {
            tail.resume();
          }
        }

        child.emit('error', error);
        maybeClose(child);
      });
    }

    function watchExit() {
      const handle = child._handle;
      const onexit = handle.onexit;
      const throughCmd = /^cmd(\.exe)?$/i.test(path.win32.basename(String(options.file)));
      handle.onexit = (exitCode, signalCode) => {
        exited = true;
        for (const tail of tails) {
          if (tail !== null) {
            tail.childExited(exitCode < 0);
          }
        }

        cleanUp();
        // cmd.exe given a file for its output ends with an access violation as soon as its command redirects a stream (10.31);
        // its exit code is lost, so the child reports an error in place of an exit.
        if (exitCode === ACCESS_VIOLATION && throughCmd) {
          const error = lost();
          const emit = child.emit;
          child.emit = function emitLost(name, ...rest) {
            if (name !== 'exit') {
              return emit.call(this, name, ...rest);
            }

            child.emit = emit;
            child.exitCode = null;
            return emit.call(this, 'error', error);
          };
        }

        onexit(exitCode, signalCode);
      };
    }

    function start(sync) {
      if (state !== 'waiting') {
        return 0;
      }

      state = 'started';
      stopQuiet();
      waiting.delete(control);
      delete child.pid;
      delete child.kill;
      delete child.ref;
      delete child.unref;
      let err;
      try {
        if (input !== null) {
          const name = path.join(folder, '0');
          fs.writeFileSync(name, input.collected());
          routed[0] = fs.openSync(name, 'r');
          writers.push(routed[0]);
        }

        err = original.spawn.call(child, { ...options, stdio: routed.slice() });
      } catch (error) {
        state = 'failed';
        if (sync) {
          exited = true;
          for (const tail of tails) {
            if (tail !== null) {
              tail.destroy();
            }
          }

          cleanUp();
          throw error;
        }

        fail(error);
        return 0;
      } finally {
        if (state === 'started') {
          cleanUp();
        }
      }

      expose();
      watchExit();
      if (!refed) {
        child.unref();
      }

      for (const tail of tails) {
        if (tail !== null) {
          tail.begin();
        }
      }

      return err;
    }

    child.spawnfile = options.file;
    child.spawnargs = options.args === undefined ? [] : options.args;
    expose();
    if (input === null) {
      return start(true);
    }

    Object.defineProperty(child, 'pid', {
      configurable: true,
      enumerable: true,
      get() {
        start(false);
        const own = Object.getOwnPropertyDescriptor(child, 'pid');
        return own !== undefined && 'value' in own ? own.value : undefined;
      },
      set(value) {
        Object.defineProperty(child, 'pid', { value, writable: true, enumerable: true, configurable: true });
      },
    });
    child.kill = function kill(signal) {
      start(false);
      if (state === 'failed') {
        return false;
      }

      return original.kill.call(this, signal);
    };
    child.ref = () => {
      refed = true;
    };
    child.unref = () => {
      refed = false;
    };
    setImmediate(() => {
      if (state === 'waiting') {
        if (input.wrote) {
          watchForAnExchange(control);
        } else {
          start(false);
        }
      }
    });
    return 0;
  }

  // spawn, exec, execFile and fork all start their child here.
  function spawn(options) {
    const stdio = options == null || typeof options !== 'object' ? null : stdioOf(options.stdio);
    if (stdio === null || !stdio.some(needsPipe) || pipesWork()) {
      return original.spawn.call(this, options);
    }

    const what = unsupported(stdio, options);
    if (what !== null) {
      throw refused(what);
    }

    return throughFilesLater(this, options, stdio);
  }

  childProcess.spawnSync = spawnSync;
  childProcess.execSync = execSync;
  childProcess.execFileSync = execFileSync;
  childProcess.ChildProcess.prototype.spawn = spawn;
  require('module').syncBuiltinESMExports();
})();
