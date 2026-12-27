# The Claude Code probe — what it settled, point by point

The probe of the program the Claude Code client drives. The recordings committed now are the runs of 2026-12-21 against
2.1.352, the npm `stable` tag's and the oldest version taken since 2026-12-26 (`stable`), and 2.1.354, the `latest` tag's (`latest`), each from a scratch copy of the program through the
person's login, every launch in a scratch repository of its own outside any checkout. The recordings are curated beside this file (the README says which file is which launch,
and how they are made); the raw transcripts stay on the machine that made them. The probe's driver
is `ClaudeCodeProbeTests`, which the suite skips unless the machine opts in — the live probe is a
person's, never a continuous-integration runner's, for a runner has no login.

It first ran on 2026-10-18 against the npm `stable` channel (2.1.292) and `latest` (2.1.302), and on
2026-10-19 against 2.1.287, the oldest version taken until 2026-12-21, `stable` (2.1.292) and
`latest` (2.1.303); a version named below is where a run before 2026-12-21 first met what is said,
and its recordings are no longer kept. The runs of 2026-12-21 were against 2.1.331 too, the oldest version taken from that
day to 2026-12-26; its recordings are no longer kept either.

It ran again on 2026-11-11, against 2.1.287, the `stable` tag's 2.1.311
and the `latest` tag's 2.1.322: every point below held on all three, and the additions since the
2026-10-19 run are the ones named below beside their versions. The live proof of the client ran beside
it on the same days - Claude Code 2.1.296 (the machine's own install) and 2.1.287 (the version the
tool itself installed then where none was there) - and nothing it met moves an answer here: the floor held,
for the tool installed 2.1.287 as it needs while the registry's `latest` was 2.1.322, and on Linux
and on macOS the package's `bin/claude` is a symlink to a native executable named `claude.exe`
(an ELF binary on Linux, a Mach-O arm64 one on macOS), started directly by the system - the same
shape npm makes on Windows, minus the `.cmd` and `.ps1` shims Windows alone needs.

Every answer below held identically on each version of each run unless it names one, 2.1.331, 2.1.352
and 2.1.354 among them. Each launch was
made as a person's terminal makes it: the probe ran inside a Claude Code session, and that
session's own variables were cleared from every launch's environment (one of them changes an
answer — "The env of `--settings`" below).

## On which versions the protocol holds, and the oldest version taken

**The control protocol holds identically on every version met, 2.1.287 to 2.1.354**: the same envelope
both ways, the same initialize answer, `system/init` before every turn, the same asks and
answers, the same results and terminal reasons, and the same tool names — `Bash, Edit, Glob, Grep,
NotebookEdit, Read, StructuredOutput, WebFetch, WebSearch, Write` — on each. **The oldest Claude Code
taken is 2.1.352**, raised from 2.1.287 to 2.1.331 on 2026-12-21 and from that on 2026-12-26; nothing observed of the protocol forced it.
What differs is additive: 2.1.303's `system/init` adds `original_cwd` and `additional_directories`, its
`capabilities` add `request_marker_lists_v1` and `mcp_call_result_not_for_model_v1`, and its asks
add `decision_reason_rule_source` and `server_policy_ask_only`; 2.1.311's `capabilities` add
`interrupt_requeue_taken_v1` and `lifecycle_wakeup_source_v1`; 2.1.322's `capabilities` add
`ask_user_question_unanswered_v1` and `mcp_call_check_permissions_v1`, and its `system/init` adds
`ultrathink_available` and `ultrathink_typed_raises`; 2.1.331's `system/init` adds
`served_by_anthropic` and `sandbox_enabled`, its result lines `model_usage_since_last_result`,
`begun_message_ids` and the split of the cache's writes by their lifetime, a message of its own for an
API error `api_error_type`, and a line `system/commands_changed` comes where the person's commands
change while a launch runs; 2.1.352's `system/init` adds `auto_mode_off_by`, its lines `written_at`, its asks
`blocked_path` where a command reaches a path that is not allowed yet and `ask_only_false_cause`, its result
lines `tool_calls` (what was sent, asked to change something or only to read, refused and not) and, as an
API error's message, `api_error`, a line `system/session_metadata` comes, and `tool_result_meta` says more of a
call that did not run or whose input failed: `refused_by`, `denial_words`, `file_refusal`, `input_invalid`, `remedy`,
and of one that ran `parts` and `write_kind`. 2.1.354 adds no member to 2.1.352's, only `capabilities`. A command's
result ends in a line of Claude Code's own, `Shell cwd was reset to <the working
directory>`, after what it printed. Nothing of the protocol the client reads changed on any of them.

Since 2.1.303 every call Claude Code decides is stamped with its decision beside its result
(`tool_result_meta`, `permission_decision`): on 2.1.331 every call that ran, asked of the host or
not, failed or not, carries `accept`; every refusal `reject`; and a call with no decision failed on
its input before one was made - a member missing, a text to replace the file does not hold, a
notebook not read yet - under `<tool_use_error>`, and never ran (the launch `failed-calls`).

## The control protocol, both ways

- **The envelope nests the method inside `request.subtype`**, in both directions. A request is
  `{"type":"control_request","request_id":"<uuid>","request":{"subtype":"initialize",...}}`; an
  answer is `{"type":"control_response","response":{"subtype":"success","request_id":"<the
  request's id>","response":{...}}}` — the answer's id rides inside `response`, and there is no
  `response_to`, no `method`, no top-level `params`. A flat shape is not heard at all: the child
  answers `Unsupported control request subtype: undefined` or `Missing request on
  control_request`, and for a permission ask whose answer came in that shape the ask fails with
  `AbortError: Tool permission stream closed before response received` — and the permission stream
  stays closed for the session's remaining asks (the run of 2026-10-18). The fake `claude` does
  the same to a flat answer: it is the same silence. The child repeats each answer the host wrote
  on its own stream, as a `control_response` line.
- **`system/init` arrives before anything is asked, and again before every turn** — sixteen
  turns in each scenario, sixteen init lines, the same session and the same fields each time. It
  carries: tools, mcp servers, model, permissionMode, slash commands, terminal slash commands,
  `apiKeySource`, `claude_code_version`, output style, agents, skills, plugins, `capabilities`,
  uuid, memory paths, socket path, effort state. The initialize handshake answers with the slash
  commands, agents, output styles, models and account.
- **The ask** — `can_use_tool` — carries `tool_name`, `display_name`, `input`, `description`, the
  `tool_use_id` of the held call, and why it was asked: `decision_reason_type` `rule` for a read,
  a search, `Grep` and `Glob` (2.1.303 adds `decision_reason_rule_source: flagSettings` and
  `server_policy_ask_only`), `other` with a
  `decision_reason` for a command whose variable cannot be checked, `safetyCheck` and
  `workingDir` for protected paths (below); a write under its ask rule names no
  `decision_reason_type`, only `matched_ask_rule: {"source":"flagSettings","tool_name":"Write"}`.
  The host's answer carries `behavior` (`allow` with `updatedInput`, or `deny` with a `message`),
  nested as above, or is an error (below).
- **The stream**: `stream_event` lines carrying the wire's own events (`message_start`,
  `content_block_start` of `tool_use`/`text`/`thinking`, `content_block_delta` of
  `text_delta`/`input_json_delta`/`thinking_delta`, `content_block_stop`, `message_delta`,
  `message_stop`), whole `assistant` messages with the full provider message inside (model, usage,
  content blocks), `user` lines for replayed messages (`isReplay: true`) and for tool results
  (`tool_result` content with `is_error`), `system` lines (`status`, `post_turn_summary`,
  `task_summary`, `thinking_tokens`, and `permission_denied` and `model_fallback` below),
  `rate_limit_event` lines, and one `result` line a turn. The result line's members: `subtype`,
  `terminal_reason`, `is_error`, `num_turns`, `usage` (the plan's AgentUsage members all present:
  input/output/cache read/cache write, and `server_tool_use`'s
  `web_search_requests`/`web_fetch_requests`), `modelUsage` (per model, with the window it assumed,
  `contextWindow`), `permission_denials` (each entry `tool_name`, `tool_use_id`, `tool_input` —
  counted), `total_cost_usd`, `queued_turn_count`, `result_index`. **A `success` carries `result`
  and an error subtype carries `errors` and no `result`**; a completed turn under the schema
  carries its envelope twice — as text in `result` (`"{\"answer\":\"alpha\"}"`) and as that JSON
  in `structured_output` (`{"answer":"alpha"}`).

## The five points of the handoff turn, answered

- **(a) A second user message after the first turn's result is answered on the same stream**:
  the read turn ended `completed` with `{"answer":"alpha"}`, the next message was answered
  `completed` with `{"answer":"Blue"}` — same session, same stream, no re-launch.
- **(b) The interrupt ends the turn under way**: the request
  `{"subtype":"interrupt","cancel_queued":true}` (a host-side write, so the committed child stream
  holds its acknowledgement, not the request itself) is acknowledged by a `control_response`, and
  the counting turn's result arrived `subtype: error_during_execution`, `is_error: true`,
  `terminal_reason: aborted_streaming`, its diagnostic in `errors` and no `result` — the turn's
  part-streamed text left behind.
- **(c) A further message after the interrupt is answered, holding what went before**: asked
  "which file did you read first in this session?", the answer came `{"answer":"a.txt"}` — the
  file read before the interrupt, `completed`.
- **(d) The kinds of call under the ask rules**: a read, a write, a command, a web search, and
  the read-only `Grep` and `Glob`, were each asked about and each allowed one ran (the file read;
  `written.txt` created; the command's output `marker=settings` recorded; web results returned;
  `Grep` found `a.txt`; `Glob` listed the files), and the denied write did not run — its tool
  result is the denial's own message (`denied by the probe`), the file never existed, and the
  turn's result counted `permission_denials: 1`, the entry naming the tool, the call and the
  input.
- **(e) A call with the host silent runs nothing**: the ask for the read of `probe.txt` was never
  answered; through the 45-second window no result and no tool came. When the probe then closed
  the host's input, the ask failed (`Tool permission request failed: AbortError: Tool permission
  stream closed before response received`), the model answered around the failure, and the turn
  ended `completed` with the file unread and a denial counted — nothing ran in the silence. (The
  first run read that failure as the child's own timeout; it is the input closing, as "The host
  gone" below shows. No ask failed by itself within 45 seconds.)

## The flags

- The launch's argument list whole (the plan's Permissions passage): accepted by all three
  versions; `--session-id` must be a true UUID (a dotted name is refused at start), `--effort low`
  is taken, `--json-schema` adds a `StructuredOutput` tool to `system/init`'s tools,
  `--no-session-persistence` and `DISABLE_COMPACT` in the settings' `env` are accepted under
  streamed input.
- **`--permission-prompt-tool stdio` is what sends an ask to the host; `--permission-prompts host`
  alone does not.** Launched with `--permission-prompt-tool stdio` alone, the read was asked and
  ran; with `--permission-prompts host` alone, with neither, and with `-p` and
  `--permission-prompts host` alone, nothing was asked: the call was denied on the spot, a
  `system/permission_denied` line saying so (`decision_reason_type: rule`, `Claude requested
  permissions to use Read, but you haven't granted it yet.`), the tool result the same words, the
  denial counted. The launch keeps both flags; the first is the one that does the work.
- **`--model` with a model's id runs that model as written, and the stream names it**:
  `claude-fable-5-2`, `claude-opus-5-6`, `claude-sonnet-5-6` (the scenario's) and
  `claude-haiku-5-5` each ran on each version, named in every `system/init` and in every
  assistant message. An id the provider does not know is named in `system/init` as given, and
  every turn ends in an API error (below).
- **No session file is written**: under `--no-session-persistence`, with `-p` and without, no
  launch of the 21 on any version left `<session id>.jsonl` under the projects directory, nor the
  `mcp-message` and `deny-rules` launches of 2026-10-26 (below). Each
  launch does leave an empty `memory` directory there, under the working directory's name.
- `--max-turns` and `--max-budget-usd` hold without `-p` (the help says "only works with
  --print"): see the results below.
- `permissions.ask` in `--settings` is an **array** of rule strings; an object there is refused
  and the whole settings file does not load (the run of 2026-10-18).
- A schema-enforcing turn: the model is nudged by a harness-side `user` message
  (`[structured-output-enforce] You MUST call the StructuredOutput tool...`) and the turn's
  result arrives as the envelope, on the first turn and on later turns alike.
- `total_cost_usd` under the login: a real, small number, the launch's running total — every
  result line a launch completed is nonzero, and a turn that never reached the provider adds
  nothing (an unknown model's results say exactly 0). What the number stands for under a
  subscription's rates stays with the prices slice.

## The `-p` half

**With `-p` the launch speaks the same protocol streamed both ways**: the initialize answer,
`system/init`, the ask and its answer, the same result line; it does not end after its first
result while its input is open (fifteen seconds later it was still there), and a second message
was answered on the same stream. `--max-budget-usd` ends its turn the same way, and
`--permission-prompts host` alone sends nothing to the host there either. No session file.

## The other results and terminal reasons

- **The turn limit**: under `--max-turns 1`, a turn whose allowed read ran and needed one more
  request ended `subtype: error_max_turns`, `terminal_reason: max_turns`, `is_error: true`,
  `errors: ["Reached maximum number of turns (1)"]`, no `result`; the write it led to never ran.
- **The budget**: under `--max-budget-usd 0.0001`, the first request spent past it while its read
  was being asked; the turn ended `subtype: error_max_budget_usd`, `terminal_reason:
  budget_exhausted`, `errors: ["Reached maximum budget ($0.0001)"]` **with the ask still waiting
  and never answered for** — the read never ran, and the host's late allow was ignored. A further
  message ended the same way at once, without a request. A result can therefore arrive while an
  ask is outstanding.
- **An error**: a model id the provider does not know (`claude-no-such-model-0-0`) ended each turn
  in a message of Claude Code's own — model `<synthetic>`, `error: model_not_found`,
  `is_api_error_message: true`, "There's an issue with the selected model (…)" — and a result
  `subtype: success`, `is_error: true`, `terminal_reason: api_error`, the same words in `result`,
  `total_cost_usd: 0`. The same shape with `error: authentication_failed` ("Not logged in · Please
  run /login") is what a launch with no credential got.
- With the interrupt's `aborted_streaming` and `completed`, the recordings hold `max_turns`,
  `budget_exhausted`, `api_error` and `blocking_limit` (below). `prompt_too_long`,
  `aborted_tools` and `error_max_structured_output_retries` were not met.

## A full context

**A full context ends the turn at `blocking_limit` and is not compacted.** The window was lowered
for that launch alone by the documented `CLAUDE_CODE_MAX_CONTEXT_TOKENS=50000` (for a model Claude
Code knows it holds only beside `DISABLE_COMPACT`, which the launch's settings set; `modelUsage`
then names `contextWindow: 50000`). Each turn read a large file: the first completed; in the second
the read was asked, allowed and ran, and the next request was refused before it was sent — a
`<synthetic>` assistant message `Prompt is too long` with `error: invalid_request`, and a result
`subtype: success`, `is_error: true`, `terminal_reason: blocking_limit`, `result: "Prompt is too
long"`. A message after it ended the same way at once. No compaction line came; the session stays
full.

## The host gone, or answering `error`

- **The host's input closed while a call waits**: the waiting ask failed (`Tool permission request
  failed: AbortError: Tool permission stream closed before response received`), nothing ran, the
  model tried once more and that call failed too (`AbortError: Stream closed`), the turn ended
  `completed` with both denials counted, and the process then exited 0 by itself, within ten
  seconds of the close.
- **The host dead** — its input and its reading end both closed at the ask, no answer given: the
  stream ends at the ask, the write never ran, and the process exited 0 by itself within fifteen
  seconds.
- **An ask the host answers `error`** —
  `{"type":"control_response","response":{"subtype":"error","request_id":...,"error":"..."}}` —
  fails the call with the host's own words (`Tool permission request failed: Error: <the
  error>`), runs nothing, and is counted by the turn's result as a denial; the turn completes.

## Protected paths and the built-in rules

**A path Claude Code protects is asked of the host, not refused before it**: a write into `.git`
and into the worktree's `.claude/settings.local.json` came as asks with `decision_reason_type:
safetyCheck` ("… which is a sensitive file", `classifier_approvable: true`), a write outside the
working directory with `decision_reason_type: workingDir` ("Path is outside allowed working
directories"), and the host's allow ran each. No built-in rule denied anything the probe asked
for: in the default mode under ask rules, the host decides every call, these included.

**The names it guards so grew after 2.1.331.** Asked to write some hundred names, 2.1.352 and 2.1.354 alike
asked as a `safetyCheck` of those 2.1.331's own list holds that were tried and, besides, of
`.pre-commit-config.yml`, `prek.toml`, `.pnpmfile.mjs`, and lefthook's files in every form - `lefthook` and `lefthook-local`, with a
leading dot or none, ending in `yml`, `yaml`, `toml`, `json` or `jsonc` - in any directory. Each is asked of the host as
the others are, so an engine whose own list lacked them would decide them all the same; this
tool's list (`AgentPolicy.ClaudeCodeGuardedPaths`) holds them too. (Runs of 2026-12-21, every ask
denied; no recording is kept of them.)

## Settings: the fallback chain, the env, and what the worktree gives

- **An empty `fallbackModel` in `--settings` takes away the chain a lower settings file names.**
  With an unknown model and a lower file's `"fallbackModel": ["claude-haiku-5-5"]` — the scratch
  repository's project settings, read beside the user's, standing in for the user's own file,
  which the probe never writes — a launch whose settings named no fallback failed over
  (`system/model_fallback`, `trigger: model_not_found`, `original_model`, `fallback_model`, the
  turn answered by `claude-haiku-5-5`); the same launch with `"fallbackModel": []` did not, and
  ended in the API error. That is the documented rule — the whole chain comes from the
  highest-precedence file that sets it — and the user's file sits below `--settings` as the
  project's does.
- **The `env` of `--settings` wins for a name another layer also sets**: over the process's own
  environment (the scenario's command printed `marker=settings` though the process set
  `PROBE_MARKER=process`), over the project's settings (`marker=settings lower=project`), and over
  **the user's own** — a scratch Claude Code directory whose `settings.json` set
  `PROBE_MARKER=user`, where a hook of the launch printed `marker=settings lower=user`. A name only
  a lower layer sets still reaches the session.
- **But a launch that inherits a desktop app's `CLAUDE_CODE_ENTRYPOINT=claude-desktop` keeps the
  process's value**: the same command printed `marker=process`. The probe found it by running
  inside such a session (its first pass, discarded, said `process` everywhere); of that session's
  variables, `CLAUDE_CODE_ENTRYPOINT` alone does it. A launch's environment must not carry a host
  Claude Code session's variables if its `env` is to hold.
- **Under `--setting-sources user` nothing of the worktree is read**: asked without a tool, the
  model found no line of the worktree's `CLAUDE.md` in its context and no skill
  `probe-worktree-skill` (`{"answer":"none; no"}`), and `system/init` listed no worktree skill;
  with `project` among the sources it lists it. A skill of the user's own directory is listed —
  under the person's login, as `<elided: the person's own>`, and from a scratch directory as
  `probe-user-skill` — while the launch's tools hold no skill tool, so none can be invoked.

## What the init line says of the machine

`apiKeySource` says `none` under the person's working login on every version, and says `none`
too with no credential at all (a scratch Claude Code directory, where every turn ends `Not logged
in`): it names an API key's source, and does not tell a login from no credential. The user's
own skills, agents and slash commands load under `--setting-sources user`. `capabilities`
advertise the interrupt protocol (`interrupt_receipt_v1`, `interrupt_cancel_queued_v1`,
`interrupt_send_now_v1`), message lifecycle (`msg_lifecycle_v1`) and more.

## The engine's tool server: an MCP server of type `sdk`, over the control channel

The launch `mcp-message`, first run on 2026-10-26 against 2.1.287, 2.1.308 and
2.1.310, with `--tools Read,Grep,Glob`, an ask rule for
`mcp__dssharness__web_search` and `mcp__dssharness__web_fetch` beside them, and `--mcp-config`
naming one server, `{"mcpServers":{"dssharness":{"type":"sdk","name":"dssharness"}}}`, beside
`--strict-mcp-config`. The host answered each MCP message as the Agent SDK does. Every answer below
held identically on all three versions, and on 2.1.331.

- **`mcp_message` holds for a host that is no SDK.** Claude Code sends each message of the server
  to its host as `{"type":"control_request","request_id":<uuid>,"request":{"subtype":"mcp_message",
  "server_name":"dssharness","message":<the JSON-RPC message>}}`, and takes the host's answer as
  `{"type":"control_response","response":{"subtype":"success","request_id":<its id>,"response":
  {"mcp_response":<the JSON-RPC reply>}}}`, which it writes back on its stream as it does every
  answer of the host's.
- **The server is connected before the launch's init**, its first message sent even before Claude
  Code answers the host's own `initialize`: `initialize` (`protocolVersion` `2025-11-25`, empty
  `capabilities`, its `clientInfo`), then `notifications/initialized` - a notification, whose
  answer is an empty result - then `tools/list`. An answer of `2024-11-05` to its `initialize` was
  taken.
- **The server's tools stand beside `--tools`**: `--tools` named none of them, and every init lists
  both, with `mcp_servers` `[{"name":"dssharness","status":"connected","source":"sdk"}]`.
- **Each call is asked of the host first, by its ask rule**: a `can_use_tool` naming
  `mcp__dssharness__web_search`, carrying `mcp_server` `{"name":"dssharness","source":"sdk"}` and the
  call's input, and only once the host allowed it the call itself, as `tools/call` with `name`
  `web_search`, the input as `arguments`, and `_meta` naming the call the host was asked about,
  `{"claudecode/toolUseId":<the call's tool_use_id>,"progressToken":2}`. The server's text was the
  call's result, and the model answered from it.
- **A call the host denies is never sent**: the fetch was asked about, denied, and no `tools/call`
  followed.

So the engine serves the server in its own process on every version taken, and the hidden
`serve-harness-tools` - a separate process, the transport it would need where this does not
hold - is not built.

## Claude Code's own deny rules: a file tool's refusal told by its result alone

The launch `deny-rules`, first run on 2026-10-26 against the same three versions after the client's live
smoke saw a read of a credential slot refused with nothing told the host - since the launch's
settings carry a read of each slot as a deny rule, beside the ask rules. Its settings denied
`Read(<outside>/**)`, `Edit(<outside>/**)` and `Bash(rm:*)`, and the model was asked, a turn each, to
read a file there with `Read`, search the directory with `Grep`, write a file there with `Write`,
run `rm -f` with `Bash` and, from the runs of 2026-12-21 on, edit a file there with `Edit` and with `NotebookEdit` and
list the directory with `Glob`. Nothing was asked of the host, and nothing ran, on any version.

- **A file tool's call is refused as Claude Code reads its input, told by its result alone**: no
  `can_use_tool`, no `system/permission_denied` line, and the result `<tool_use_error>File is in a
  directory that is denied by your permission settings.</tool_use_error>`, the same words on every
  version, for the read, the write and the edit alike, its meta stamped with the permission
  decision `{"decision":"reject","source":"config","reason_type":"rule"}` and no
  `non_execution_kind` (2.1.287 stamped nothing). The notebook's edit failed first on its input, for
  it had not been read. A reader that took a stamped decision for a call that
  ran would read the refusal as a call run unasked: a decision `reject` is a call that did not run.
- **A search's and a command's are told by a `system/permission_denied` line besides** (`Permission
  to read <outside> has been denied.`, `Permission to use Bash with command rm -f ... has been
  denied.`), their results the same words, stamped `non_execution_kind` `permission-rule` on every
  version, and since 2.1.308 the decision `reject` by a `rule` (`subcommandResults` for the command).

So `ClaudeLine.CallResult.RefusedByRule` reads a refusal by its result's words with the `reject`
stamp beside them, and the client counts and records it once as Claude Code's own denial, however many lines tell it.

## An Edit after a ranged Read

The launch `ranged-edit`, first run on 2026-11-04 against 2.1.311 and 2.1.318, with
`--tools Read,Edit`, a file of eight lines and a host that allows every ask. Every answer below held
identically on both versions, and on 2.1.331.

- **An `Edit` is taken after a `Read` with `offset` and `limit`, inside the range that read
  reached and outside it.** The ranged read (offset 2, limit 3) was asked about and allowed; both
  edits - one whose old string stood on a line the read reached, one whose stood well past it -
  were each asked of the host, neither refused by itself, no `permission_denied` line, and both
  writes ran. Claude Code enforces no read-before-edit of its own for a ranged read.

So the graph tool's `edit` operation is not given on Claude Code: an agent that means to change a body reads its lines with `Read` and the range the
answer gave, and Edits them - which costs the lines, not the file.

## Not settled by this run

- **What `apiKeySource` says under a key from the slot**: no key was in any launch's
  environment, and none was made for the probe — the one sign-in available without a new
  credential is the person's login, which says `none`.
- **The user's own fallback chain, live**: the empty `fallbackModel` was shown to take away a
  lower file's chain with the project's settings standing in for the user's; a chain in the
  user's own `settings.json` was not, since that is the person's file, and a scratch Claude Code
  directory has no login under which a request can fail over.
- **Whether a waiting ask ever fails by itself**: the silent host was measured for 45 seconds,
  and nothing failed until the input closed; a longer silence was not.
- **A built-in rule that denies outright**: none was met — every protected path the probe tried
  was asked of the host. Paths that are the person's own (their Claude Code settings, their home)
  were not tried, by design.
- **What `total_cost_usd` stands for under a subscription's rates**: the prices slice's.
