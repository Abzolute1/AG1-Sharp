"""Writes the provider SSE fixtures (design spec P5.5; plan revision 61, design notes C4).

Each fixture is stated once below, as the events a server sends. From that one statement this script writes the
stream (<name>.sse) and, beside it, the SSE events it must decode to (<name>.sse-events.json), so that the two cannot
drift apart and neither comes from the decoder under test. The protocol content follows P5.4 contracts 5 and 6.

The neutral events an adapter must map each stream to are stated by hand beside it (plan revision 62,
design notes C7, for Anthropic; plan revision 63, design notes C6, for the
OpenAI-compatible protocol) and written to <name>.model-events.json, in the model codec's form, with the count of
events the adapter ignores. They are not taken from the adapter.

Run from the repository root:  python fixtures/providers/author.py
The output is committed; run it again only after changing a statement here, and commit both together.
"""
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
MIB2 = 2 * 1024 * 1024


def j(obj):
    return json.dumps(obj, separators=(',', ':'), ensure_ascii=False)


class Stream:
    """A stream being stated: its text, the events it must decode to, and how it must end."""

    def __init__(self, eol='\n', bom=False):
        self.eol, self.text, self.events, self.end, self.error = eol, '﻿' if bom else '', [], 'complete', None
        self.model, self.ignored = None, 0

    def line(self, text):
        self.text += text + self.eol

    def event(self, name, data, id=None, retry=None):
        """An event with a name (Anthropic's form); data is an object written as one JSON line."""
        if name is not None:
            self.line('event: ' + name)
        if id is not None:
            self.line('id: ' + id)
        if retry is not None:
            self.line('retry: ' + str(retry))
        payload = data if isinstance(data, str) else j(data)
        for part in payload.split('\n'):
            self.line('data: ' + part)
        self.line('')
        self.events.append({k: v for k, v in (('event', name or 'message'), ('data', payload), ('id', id), ('retry', retry)) if v is not None})

    def data(self, data):
        """A nameless event (the OpenAI-compatible form)."""
        self.event(None, data)

    def comment(self, text):
        self.line(':' + text)

    def truncate(self, cut=None):
        """Ends the stream without the last event's blank line, or cut part-way through its last line."""
        last = self.events.pop()
        blank = self.eol
        assert self.text.endswith(blank)
        self.text = self.text[: -len(blank)]
        if cut is not None:
            self.text = self.text[: len(self.text) - cut]
        self.end = 'truncated'
        return last

    def write(self, folder, name):
        os.makedirs(os.path.join(HERE, folder), exist_ok=True)
        with open(os.path.join(HERE, folder, name + '.sse'), 'wb') as f:
            f.write(self.text.encode('utf-8'))
        expected = {'events': self.events, 'end': self.end}
        if self.error:
            expected['error'] = self.error
        with open(os.path.join(HERE, folder, name + '.sse-events.json'), 'wb') as f:
            f.write((json.dumps(expected, indent=1, ensure_ascii=False) + '\n').encode('utf-8'))
        if self.model is not None:
            with open(os.path.join(HERE, folder, name + '.model-events.json'), 'wb') as f:
                f.write((json.dumps({'events': self.model, 'ignored': self.ignored}, indent=1, ensure_ascii=False) + '\n').encode('utf-8'))


# ---- Neutral events, in the model codec's form (P3.4 contract 5; plan revision 62, C1) ----

def U(i, o, c=0):
    e = {'event': 'usage', 'input': i, 'output': o}
    if c:
        e['cachedInput'] = c
    return e


def T(text):
    return {'event': 'text-delta', 'text': text}


def TH(text):
    return {'event': 'thinking-delta', 'text': text}


def SIG(signature):
    return {'event': 'thinking-signature', 'signature': signature}


def TS(id, name):
    return {'event': 'tool-call-start', 'id': id, 'name': name}


def TA(id, delta):
    return {'event': 'tool-call-args-delta', 'id': id, 'delta': delta}


def TE(id):
    return {'event': 'tool-call-end', 'id': id}


def OP(json_text, boundary=False):
    e = {'event': 'opaque', 'json': json_text}
    if boundary:
        e['boundary'] = True
    return e


def STOP(reason):
    return {'event': 'stop', 'reason': reason}


def ERR(cls, code, message=None):
    # The provider's words are kept to be shown (audit 2026-12-02, P3); they never decide the class.
    error = {'event': 'error', 'class': cls, 'code': code}
    if message is not None:
        error['message'] = message
    return error


# ---- Anthropic Messages (contract 5) ----

def start(s, input_tokens=25, cache_read=None):
    usage = {'input_tokens': input_tokens, 'output_tokens': 1}
    if cache_read is not None:
        usage['cache_read_input_tokens'] = cache_read
    s.event('message_start', {'type': 'message_start', 'message': {'id': 'msg_01', 'type': 'message', 'role': 'assistant', 'model': 'claude-opus-5-5',
                                                                     'content': [], 'stop_reason': None, 'stop_sequence': None, 'usage': usage}})


def block(s, index, content_block):
    s.event('content_block_start', {'type': 'content_block_start', 'index': index, 'content_block': content_block})


def delta(s, index, d):
    s.event('content_block_delta', {'type': 'content_block_delta', 'index': index, 'delta': d})


def stop_block(s, index):
    s.event('content_block_stop', {'type': 'content_block_stop', 'index': index})


def finish(s, reason, output_tokens=15, stop=True):
    s.event('message_delta', {'type': 'message_delta', 'delta': {'stop_reason': reason, 'stop_sequence': 'END' if reason == 'stop_sequence' else None},
                              'usage': {'output_tokens': output_tokens}})
    if stop:
        s.event('message_stop', {'type': 'message_stop'})


def text(s, index, *parts):
    block(s, index, {'type': 'text', 'text': ''})
    for part in parts:
        delta(s, index, {'type': 'text_delta', 'text': part})
    stop_block(s, index)


def tool(s, index, id, name, *parts):
    block(s, index, {'type': 'tool_use', 'id': id, 'name': name, 'input': {}})
    for part in parts:
        delta(s, index, {'type': 'input_json_delta', 'partial_json': part})
    stop_block(s, index)


def anthropic():
    out = {}

    def make(name, eol='\n', bom=False):
        s = Stream(eol, bom)
        out[name] = s
        return s

    s = make('text-simple'); start(s); text(s, 0, 'Hello.'); finish(s, 'end_turn')
    s = make('text-many-deltas'); start(s); text(s, 0, 'Hel', 'lo, ', 'wor', 'ld', '.'); finish(s, 'end_turn')
    s = make('text-unicode'); start(s); text(s, 0, 'Grüße, ', '日本語 ', '😀.'); finish(s, 'end_turn')
    s = make('text-empty-block'); start(s); text(s, 0); finish(s, 'end_turn', 1)
    s = make('thinking-then-text'); start(s)
    block(s, 0, {'type': 'thinking', 'thinking': ''}); delta(s, 0, {'type': 'thinking_delta', 'thinking': 'Look at the file first.'})
    delta(s, 0, {'type': 'signature_delta', 'signature': 'EqQBCgIYAhIM1gbcDa9GJwZA2b3hGgxBdjrkzLoky3dl1pkiMOYds'}); stop_block(s, 0)
    text(s, 1, 'Done.'); finish(s, 'end_turn')
    s = make('thinking-then-tool'); start(s)
    block(s, 0, {'type': 'thinking', 'thinking': ''}); delta(s, 0, {'type': 'thinking_delta', 'thinking': 'Read it.'})
    delta(s, 0, {'type': 'signature_delta', 'signature': 'sig-0001'}); stop_block(s, 0)
    tool(s, 1, 'toolu_01', 'read', '{"path":', '"a.txt"}'); finish(s, 'tool_use')
    s = make('tool-single'); start(s); tool(s, 0, 'toolu_01', 'read', '{"pa', 'th": "a.txt"}'); finish(s, 'tool_use')
    s = make('tool-empty-input'); start(s); tool(s, 0, 'toolu_01', 'ls'); finish(s, 'tool_use')
    s = make('tool-multiple'); start(s); text(s, 0, 'Reading both.')
    tool(s, 1, 'toolu_01', 'read', '{"path":"a.txt"}'); tool(s, 2, 'toolu_02', 'read', '{"path":', '"b.txt"}'); finish(s, 'tool_use')
    s = make('tool-invalid-json'); start(s); tool(s, 0, 'toolu_01', 'read', '{"path": "a.t'); finish(s, 'tool_use')
    s = make('tool-wrong-schema'); start(s); tool(s, 0, 'toolu_01', 'read', '{"file":42}'); finish(s, 'tool_use')
    s = make('pings-between-blocks'); start(s); s.event('ping', {'type': 'ping'}); text(s, 0, 'One.'); s.event('ping', {'type': 'ping'})
    tool(s, 1, 'toolu_01', 'ls', '{}'); s.event('ping', {'type': 'ping'}); finish(s, 'tool_use')
    s = make('usage-cache-read'); start(s, 2048, cache_read=1800); text(s, 0, 'Cached.'); finish(s, 'end_turn', 3)
    s = make('stop-stop-sequence'); start(s); text(s, 0, 'Up to the'); finish(s, 'stop_sequence')
    s = make('stop-max-tokens'); start(s); text(s, 0, 'Cut off'); finish(s, 'max_tokens', 8192)
    s = make('stop-refusal'); start(s); text(s, 0, 'I can'); finish(s, 'refusal')
    s = make('stop-pause-turn'); start(s); finish(s, 'pause_turn', 2)
    s = make('error-mid-stream'); start(s); block(s, 0, {'type': 'text', 'text': ''}); delta(s, 0, {'type': 'text_delta', 'text': 'Par'})
    s.event('error', {'type': 'error', 'error': {'type': 'overloaded_error', 'message': 'Overloaded'}})
    s = make('error-first'); s.event('error', {'type': 'error', 'error': {'type': 'rate_limit_error', 'message': 'Slow down'}})
    s = make('truncated-after-delta'); start(s); block(s, 0, {'type': 'text', 'text': ''}); delta(s, 0, {'type': 'text_delta', 'text': 'Half'})
    delta(s, 0, {'type': 'text_delta', 'text': ' more'}); s.truncate()
    s = make('truncated-mid-line'); start(s); text(s, 0, 'Almost'); s.event('message_delta', {'type': 'message_delta', 'delta': {'stop_reason': 'end_turn', 'stop_sequence': None}, 'usage': {'output_tokens': 4}})
    s.truncate(cut=7)
    s = make('truncated-no-stop'); start(s); text(s, 0, 'No stop.'); finish(s, 'end_turn', stop=False)
    s = make('unknown-event'); start(s); s.event('content_block_annotation', {'type': 'content_block_annotation', 'index': 0}); text(s, 0, 'Known.'); finish(s, 'end_turn')
    s = make('unknown-block-type'); start(s); block(s, 0, {'type': 'redacted_thinking', 'data': 'EmwKAhgB'}); stop_block(s, 0); text(s, 1, 'After.'); finish(s, 'end_turn')
    s = make('crlf-endings', eol='\r\n'); start(s); text(s, 0, 'Windows lines.'); finish(s, 'end_turn')
    s = make('cr-endings', eol='\r'); start(s); text(s, 0, 'Old Mac lines.'); finish(s, 'end_turn')
    s = make('comments-and-bom', bom=True); s.comment(' keep-alive'); start(s); s.comment(''); text(s, 0, 'Commented.'); s.comment(' bye'); finish(s, 'end_turn')
    s = make('ids-and-retry'); s.event('message_start', {'type': 'message_start', 'message': {'id': 'msg_01', 'type': 'message', 'role': 'assistant', 'model': 'claude-opus-5-5', 'content': [], 'stop_reason': None, 'stop_sequence': None, 'usage': {'input_tokens': 9, 'output_tokens': 1}}}, id='e1', retry=3000)
    text(s, 0, 'Ids.'); finish(s, 'end_turn')
    for e in s.events[1:]:
        e['id'] = 'e1'  # an id stays until another replaces it
    s = make('oversized-event'); start(s); block(s, 0, {'type': 'text', 'text': ''})
    big = {'type': 'content_block_delta', 'index': 0, 'delta': {'type': 'text_delta', 'text': 'x' * (MIB2 + 16)}}
    s.line('event: content_block_delta'); s.line('data: ' + j(big)); s.line(''); s.end = 'error'; s.error = 'AG1-PRV-009'
    s = make('fallback-mid-stream'); start(s)
    block(s, 0, {'type': 'thinking', 'thinking': ''}); delta(s, 0, {'type': 'thinking_delta', 'thinking': 'Plan.'})
    delta(s, 0, {'type': 'signature_delta', 'signature': 'sig-a'}); stop_block(s, 0)
    tool(s, 1, 'toolu_01', 'read', '{"path":"a.txt"}')
    switch = {'type': 'fallback', 'from': {'model': 'claude-opus-5-5'}, 'to': {'model': 'claude-opus-5'}}
    block(s, 2, switch); stop_block(s, 2)
    text(s, 3, 'Answer.'); finish(s, 'end_turn')
    s = make('stop-max-tokens-with-call'); start(s); tool(s, 0, 'toolu_01', 'read', '{"path": "a.t'); finish(s, 'max_tokens', 8192)
    s = make('thinking-omitted'); start(s)
    block(s, 0, {'type': 'thinking', 'thinking': ''}); delta(s, 0, {'type': 'signature_delta', 'signature': 'sig-omitted'}); stop_block(s, 0)
    text(s, 1, 'Done.'); finish(s, 'end_turn')

    # The neutral events each stream maps to (contract 5's table). Input is every input token, cached or not; usage is
    # emitted as increments of the cumulative figures, so message_start's output of 1 and a final 15 give 1, then 14.
    U0 = U(25, 1)
    END = [U(0, 14), STOP('EndTurn')]
    TOOL = [U(0, 14), STOP('ToolUse')]
    TRUNC = ERR('External', 'AG1-PRV-010')
    expectations = {
        'text-simple': [U0, T('Hello.')] + END,
        'text-many-deltas': [U0, T('Hel'), T('lo, '), T('wor'), T('ld'), T('.')] + END,
        'text-unicode': [U0, T('Grüße, '), T('日本語 '), T('😀.')] + END,
        'text-empty-block': [U0, STOP('EndTurn')],
        'thinking-then-text': [U0, TH('Look at the file first.'), SIG('EqQBCgIYAhIM1gbcDa9GJwZA2b3hGgxBdjrkzLoky3dl1pkiMOYds'), T('Done.')] + END,
        'thinking-then-tool': [U0, TH('Read it.'), SIG('sig-0001'), TS('toolu_01', 'read'), TA('toolu_01', '{"path":'), TA('toolu_01', '"a.txt"}'), TE('toolu_01')] + TOOL,
        'tool-single': [U0, TS('toolu_01', 'read'), TA('toolu_01', '{"pa'), TA('toolu_01', 'th": "a.txt"}'), TE('toolu_01')] + TOOL,
        'tool-empty-input': [U0, TS('toolu_01', 'ls'), TE('toolu_01')] + TOOL,
        'tool-multiple': [U0, T('Reading both.'), TS('toolu_01', 'read'), TA('toolu_01', '{"path":"a.txt"}'), TE('toolu_01'),
                          TS('toolu_02', 'read'), TA('toolu_02', '{"path":'), TA('toolu_02', '"b.txt"}'), TE('toolu_02')] + TOOL,
        'tool-invalid-json': [U0, TS('toolu_01', 'read'), TA('toolu_01', '{"path": "a.t'), TE('toolu_01')] + TOOL,
        'tool-wrong-schema': [U0, TS('toolu_01', 'read'), TA('toolu_01', '{"file":42}'), TE('toolu_01')] + TOOL,
        'pings-between-blocks': [U0, T('One.'), TS('toolu_01', 'ls'), TA('toolu_01', '{}'), TE('toolu_01')] + TOOL,
        'usage-cache-read': [U(2048 + 1800, 1, 1800), T('Cached.'), U(0, 2), STOP('EndTurn')],
        'stop-stop-sequence': [U0, T('Up to the')] + END,
        'stop-max-tokens': [U0, T('Cut off'), U(0, 8191), STOP('MaxTokens')],
        'stop-refusal': [U0, T('I can'), U(0, 14), STOP('Refusal')],
        'stop-pause-turn': [U0, U(0, 1), STOP('PauseTurn')],
        'error-mid-stream': [U0, T('Par'), ERR('Transient', 'AG1-PRV-017', 'Overloaded')],
        'error-first': [ERR('Transient', 'AG1-PRV-017', 'Slow down')],
        'truncated-after-delta': [U0, T('Half'), TRUNC],  # the cut-off last event is never dispatched
        'truncated-mid-line': [U0, T('Almost'), TRUNC],
        'truncated-no-stop': [U0, T('No stop.'), U(0, 14), TRUNC],
        'unknown-event': ([U0, T('Known.')] + END, 1),
        'unknown-block-type': [U0, OP('{"type":"redacted_thinking","data":"EmwKAhgB"}'), T('After.')] + END,
        'crlf-endings': [U0, T('Windows lines.')] + END,
        'cr-endings': [U0, T('Old Mac lines.')] + END,
        'comments-and-bom': [U0, T('Commented.')] + END,
        'ids-and-retry': [U(9, 1), T('Ids.')] + END,
        'oversized-event': [U0, ERR('External', 'AG1-PRV-009')],
        'fallback-mid-stream': [U0, TH('Plan.'), SIG('sig-a'), TS('toolu_01', 'read'), TA('toolu_01', '{"path":"a.txt"}'), TE('toolu_01'),
                                OP(j(switch), boundary=True), T('Answer.')] + END,
        'thinking-omitted': [U0, SIG('sig-omitted'), T('Done.')] + END,
        'stop-max-tokens-with-call': [U0, TS('toolu_01', 'read'), TA('toolu_01', '{"path": "a.t'), TE('toolu_01'), U(0, 8191), STOP('MaxTokens')],
    }
    assert sorted(expectations) == sorted(out), sorted(set(out) ^ set(expectations))
    for name, stated in expectations.items():
        events, ignored = stated if isinstance(stated, tuple) else (stated, 0)
        out[name].model, out[name].ignored = events, ignored
    return out


# ---- OpenAI-compatible Chat Completions (contract 6) ----

def chunk(delta=None, finish=None, usage=None, choices=True, extra=None):
    body = {'id': 'chatcmpl-1', 'object': 'chat.completion.chunk', 'created': 1763600000, 'model': 'qwen3.6-35b-a3b'}
    body['choices'] = [{'index': 0, 'delta': delta or {}, 'finish_reason': finish}] if choices else []
    if usage is not None:
        body['usage'] = usage
    if extra:
        body.update(extra)
    return body


def done(s):
    s.data('[DONE]')


def call(index, id=None, name=None, arguments=''):
    c = {'index': index}
    if id is not None:
        c.update({'id': id, 'type': 'function'})
    c['function'] = {'arguments': arguments} if name is None else {'name': name, 'arguments': arguments}
    return c


def openai():
    out = {}

    def make(name, eol='\n', bom=False):
        s = Stream(eol, bom)
        out[name] = s
        return s

    usage = {'prompt_tokens': 20, 'completion_tokens': 5, 'total_tokens': 25}
    s = make('text-simple'); s.data(chunk({'role': 'assistant', 'content': ''})); s.data(chunk({'content': 'Hello.'})); s.data(chunk(finish='stop')); s.data(chunk(choices=False, usage=usage)); done(s)
    s = make('text-many-chunks'); s.data(chunk({'role': 'assistant'}))
    for part in ['Hel', 'lo, ', 'wor', 'ld', '.']:
        s.data(chunk({'content': part}))
    s.data(chunk(finish='stop')); done(s)
    s = make('text-unicode'); s.data(chunk({'role': 'assistant', 'content': 'Grüße, 日本語 😀.'})); s.data(chunk(finish='stop')); done(s)
    s = make('reasoning-then-text'); s.data(chunk({'role': 'assistant', 'reasoning_content': 'Think '})); s.data(chunk({'reasoning_content': 'first.'}))
    s.data(chunk({'content': 'Answer.'})); s.data(chunk(finish='stop')); done(s)
    s = make('tool-single'); s.data(chunk({'role': 'assistant', 'tool_calls': [call(0, 'call_1', 'read')]}))
    s.data(chunk({'tool_calls': [call(0, arguments='{"pa')]})); s.data(chunk({'tool_calls': [call(0, arguments='th":"a.txt"}')]}))
    s.data(chunk(finish='tool_calls')); done(s)
    s = make('tool-multiple'); s.data(chunk({'role': 'assistant', 'tool_calls': [call(0, 'call_1', 'read', '{"path":"a.txt"}')]}))
    s.data(chunk({'tool_calls': [call(1, 'call_2', 'read', '{"path":"b.txt"}')]})); s.data(chunk(finish='tool_calls')); done(s)
    s = make('tool-interleaved'); s.data(chunk({'role': 'assistant', 'tool_calls': [call(0, 'call_1', 'read'), call(1, 'call_2', 'grep')]}))
    s.data(chunk({'tool_calls': [call(1, arguments='{"pattern":')]})); s.data(chunk({'tool_calls': [call(0, arguments='{"path":"a.txt"}')]}))
    s.data(chunk({'tool_calls': [call(1, arguments='"x"}')]})); s.data(chunk(finish='tool_calls')); done(s)
    s = make('tool-invalid-json'); s.data(chunk({'role': 'assistant', 'tool_calls': [call(0, 'call_1', 'read', '{"path": "a')]})); s.data(chunk(finish='tool_calls')); done(s)
    s = make('text-then-tool'); s.data(chunk({'role': 'assistant', 'content': 'Looking.'})); s.data(chunk({'tool_calls': [call(0, 'call_1', 'ls', '{}')]})); s.data(chunk(finish='tool_calls')); done(s)
    s = make('finish-length'); s.data(chunk({'role': 'assistant', 'content': 'Cut'})); s.data(chunk(finish='length')); done(s)
    s = make('finish-content-filter'); s.data(chunk({'role': 'assistant', 'content': ''})); s.data(chunk(finish='content_filter')); done(s)
    s = make('usage-cached'); s.data(chunk({'role': 'assistant', 'content': 'Cached.'})); s.data(chunk(finish='stop'))
    s.data(chunk(choices=False, usage={'prompt_tokens': 2048, 'completion_tokens': 3, 'total_tokens': 2051, 'prompt_tokens_details': {'cached_tokens': 1800}})); done(s)
    s = make('usage-on-finish'); s.data(chunk({'role': 'assistant', 'content': 'Both.'})); s.data(chunk(finish='stop', usage=usage)); done(s)
    s = make('usage-absent'); s.data(chunk({'role': 'assistant', 'content': 'No usage.'})); s.data(chunk(finish='stop')); done(s)
    s = make('llama-timings'); s.data(chunk({'role': 'assistant', 'content': 'Local.'}))
    s.data(chunk(finish='stop', usage={'prompt_tokens': 2048, 'completion_tokens': 5, 'total_tokens': 2053}, extra={'timings': {'cache_n': 1536, 'prompt_n': 512, 'predicted_n': 5}})); done(s)
    s = make('role-only-first'); s.data(chunk({'role': 'assistant'})); s.data(chunk({'content': 'Then text.'})); s.data(chunk(finish='stop')); done(s)
    s = make('empty-choices-mid'); s.data(chunk({'role': 'assistant', 'content': 'A'})); s.data(chunk(choices=False)); s.data(chunk({'content': 'B'})); s.data(chunk(finish='stop')); done(s)
    s = make('error-chunk'); s.data(chunk({'role': 'assistant', 'content': 'Par'})); s.data({'error': {'message': 'The server is busy.', 'type': 'server_error', 'code': 503}})
    s = make('error-first'); s.data({'error': {'message': 'Invalid key.', 'type': 'invalid_request_error', 'code': 'invalid_api_key'}})
    s = make('truncated-no-done'); s.data(chunk({'role': 'assistant', 'content': 'No done.'})); s.data(chunk(finish='stop'))
    s = make('truncated-mid-chunk'); s.data(chunk({'role': 'assistant', 'content': 'Half'})); s.data(chunk({'content': ' a chunk'})); s.truncate(cut=12)
    s = make('truncated-before-blank'); s.data(chunk({'role': 'assistant', 'content': 'x'})); done(s); s.truncate()
    s = make('unknown-fields'); s.data(chunk({'role': 'assistant', 'content': 'Known.', 'refusal': None}, extra={'system_fingerprint': 'fp_1', 'service_tier': 'default'})); s.data(chunk(finish='stop')); done(s)
    s = make('crlf-endings', eol='\r\n'); s.data(chunk({'role': 'assistant', 'content': 'Windows lines.'})); s.data(chunk(finish='stop')); done(s)
    s = make('comments-and-bom', bom=True); s.comment(' ping'); s.data(chunk({'role': 'assistant', 'content': 'Commented.'})); s.comment(''); s.data(chunk(finish='stop')); done(s)
    s = make('multiline-data'); s.line('data: {"id":"chatcmpl-1",'); s.line('data: "choices":[{"index":0,"delta":{"content":"Two lines."},"finish_reason":null}]}'); s.line('')
    s.events.append({'event': 'message', 'data': '{"id":"chatcmpl-1",\n"choices":[{"index":0,"delta":{"content":"Two lines."},"finish_reason":null}]}'})
    s.data(chunk(finish='stop')); done(s)
    s = make('field-without-space'); s.line('data:' + j(chunk({'role': 'assistant', 'content': 'Tight.'}))); s.line('')
    s.events.append({'event': 'message', 'data': j(chunk({'role': 'assistant', 'content': 'Tight.'}))}); s.data(chunk(finish='stop')); done(s)
    s = make('oversized-chunk'); s.data(chunk({'role': 'assistant'}))
    s.line('data: ' + j(chunk({'content': 'x' * (MIB2 + 16)}))); s.line(''); s.end = 'error'; s.error = 'AG1-PRV-009'
    s = make('unknown-event'); s.event('keepalive', {'type': 'keepalive'}); s.data(chunk({'role': 'assistant', 'content': 'Known.'})); s.data(chunk(finish='stop')); done(s)
    s = make('reasoning-tool-local'); s.data(chunk({'role': 'assistant', 'reasoning_content': 'Read the file.'}))
    s.data(chunk({'tool_calls': [call(0, 'call_7', 'read', '{"path":')]})); s.data(chunk({'tool_calls': [call(0, arguments='"a.txt"}')]}))
    s.data(chunk(finish='tool_calls', usage={'prompt_tokens': 900, 'completion_tokens': 30, 'total_tokens': 930}, extra={'timings': {'cache_n': 640, 'prompt_n': 260, 'predicted_n': 30}})); done(s)
    s = make('tool-repeated-id'); s.data(chunk({'role': 'assistant', 'tool_calls': [call(0, 'call_1', 'read', '{"pa')]}))
    s.data(chunk({'tool_calls': [call(0, 'call_1', 'read', 'th":"a.txt"}')]})); s.data(chunk(finish='tool_calls')); done(s)
    s = make('done-without-finish'); s.data(chunk({'role': 'assistant', 'content': 'x'})); done(s)
    # A server that writes its error as an `error:` line: not an SSE field, so the decoder ignores it (an assumed form).
    s = make('error-field-line'); s.data(chunk({'role': 'assistant', 'content': 'Par'})); s.line('error: ' + j({'error': {'code': 500, 'message': 'The server failed.', 'type': 'server_error'}})); s.line('')

    # The neutral events each stream maps to (contract 6). The finish ends every open call; the Stop waits for [DONE],
    # after the usage chunk. Input is prompt_tokens, every prompt token; cached input is cached_tokens, or else
    # llama.cpp's timings.cache_n in the chunk that carries the usage.
    END = [STOP('EndTurn')]
    TOOL = [STOP('ToolUse')]
    TRUNC = ERR('External', 'AG1-PRV-010')
    expectations = {
        'text-simple': [T('Hello.'), U(20, 5)] + END,
        'text-many-chunks': [T('Hel'), T('lo, '), T('wor'), T('ld'), T('.')] + END,
        'text-unicode': [T('Grüße, 日本語 😀.')] + END,
        'reasoning-then-text': [TH('Think '), TH('first.'), T('Answer.')] + END,
        'tool-single': [TS('call_1', 'read'), TA('call_1', '{"pa'), TA('call_1', 'th":"a.txt"}'), TE('call_1')] + TOOL,
        'tool-multiple': [TS('call_1', 'read'), TA('call_1', '{"path":"a.txt"}'), TS('call_2', 'read'), TA('call_2', '{"path":"b.txt"}'), TE('call_1'), TE('call_2')] + TOOL,
        'tool-interleaved': [TS('call_1', 'read'), TS('call_2', 'grep'), TA('call_2', '{"pattern":'), TA('call_1', '{"path":"a.txt"}'), TA('call_2', '"x"}'), TE('call_1'), TE('call_2')] + TOOL,
        'tool-invalid-json': [TS('call_1', 'read'), TA('call_1', '{"path": "a'), TE('call_1')] + TOOL,
        'text-then-tool': [T('Looking.'), TS('call_1', 'ls'), TA('call_1', '{}'), TE('call_1')] + TOOL,
        'finish-length': [T('Cut'), STOP('MaxTokens')],
        'finish-content-filter': [STOP('Refusal')],
        'usage-cached': [T('Cached.'), U(2048, 3, 1800)] + END,
        'usage-on-finish': [T('Both.'), U(20, 5)] + END,
        'usage-absent': [T('No usage.')] + END,
        'llama-timings': [T('Local.'), U(2048, 5, 1536)] + END,
        'role-only-first': [T('Then text.')] + END,
        'empty-choices-mid': [T('A'), T('B')] + END,
        'error-chunk': [T('Par'), ERR('Transient', 'AG1-PRV-017', 'The server is busy.')],
        'error-first': [ERR('External', 'AG1-PRV-019', 'Invalid key.')],
        'truncated-no-done': [T('No done.'), TRUNC],
        'truncated-mid-chunk': [T('Half'), TRUNC],  # the cut-off last chunk is never dispatched
        'truncated-before-blank': [T('x'), TRUNC],
        'unknown-fields': [T('Known.')] + END,
        'crlf-endings': [T('Windows lines.')] + END,
        'comments-and-bom': [T('Commented.')] + END,
        'multiline-data': [T('Two lines.')] + END,
        'field-without-space': [T('Tight.')] + END,
        'oversized-chunk': [ERR('External', 'AG1-PRV-009')],
        'unknown-event': ([T('Known.')] + END, 1),
        'reasoning-tool-local': [TH('Read the file.'), TS('call_7', 'read'), TA('call_7', '{"path":'), TA('call_7', '"a.txt"}'), TE('call_7'), U(900, 30, 640)] + TOOL,
        'tool-repeated-id': [TS('call_1', 'read'), TA('call_1', '{"pa'), TA('call_1', 'th":"a.txt"}'), TE('call_1')] + TOOL,
        'done-without-finish': [T('x'), ERR('External', 'AG1-PRV-002')],
        'error-field-line': [T('Par'), TRUNC],
    }
    assert sorted(expectations) == sorted(out), sorted(set(out) ^ set(expectations))
    for name, stated in expectations.items():
        events, ignored = stated if isinstance(stated, tuple) else (stated, 0)
        out[name].model, out[name].ignored = events, ignored
    return out


def clean(folder):
    path = os.path.join(HERE, folder)
    if os.path.isdir(path):
        for name in os.listdir(path):
            if name.endswith('.sse') or name.endswith('.sse-events.json') or name.endswith('.model-events.json'):
                os.remove(os.path.join(path, name))


for folder, fixtures in (('anthropic', anthropic()), ('openai', openai())):
    clean(folder)
    for name, stream in fixtures.items():
        stream.write(folder, name)
    print(folder, len(fixtures), 'fixtures')
