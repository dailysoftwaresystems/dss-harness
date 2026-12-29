# Working method: our own tools first, few turns, a real run

## Contents
- 1. Ask the graph first
- 2. Few turns
- 3. A change is done after a real run
- 4. Our own tool for our own work
- 5. What our own runs showed

## 1. Ask the graph first

`dssharness query-codebase-graph` reads the checkout's own graph, bound as the compiler binds it, and syncs it first. It
needs a `.harness-config` (`dssharness init`); inside a run, an agent's `graph` tool asks the same questions.

| The question | Ask | Not |
|---|---|---|
| Who calls this; is my rule kept everywhere? | `--related "<Type.Member>" --relation callers --path src` | a text search for the name |
| What does this change reach, and which tests? | `--impact "<Type.Member>"`; `--related ... --relation tests` | a guess by file names |
| Where is it declared, what stands beside it? | `--around "<Type.Member>"`, `--find "<words>"` | reading the file |
| Its text | `--body "<Type.Member>"` | the whole file |
| Every place a name, key or literal decides something | `--sites "<name or key>"`: long, so ask it once, narrowed by `--path` | |
| Words in a comment, a message or a document | a text search: the graph does not read them | the graph |

- **A fault is told with its kind.** Before a mend is called complete, the graph names the other places that do the same,
  and each is mended too or said why not. A review holds a change that does not name them.
- An extension method, or a member reached through a delegate or by reflection, may have no node of its own. Say what was
  asked and what had no answer, and search the text for that part.

## 2. Few turns

Every turn reads the whole conversation again.

1. Send together every call that needs no other call's answer: the questions of the graph, the bodies they name, the
   builds and tests that do not wait on each other.
2. Wait in one call that ends when the thing has ended, never by asking again and again, and never by ending a turn.
3. Several agents: one message for one finished piece, with its numbers. No "running", "queued" or "received".
4. Start a new conversation from a written handoff once the old one is mostly history.

## 3. A change is done after a real run

Tests hold what their writer thought of. So before a push, on the very tree pushed, the shipped `implementation` workflow
runs to its end with agents that write, on each system the change touches, in a throwaway repository that has what people
have: linked worktrees beside and inside the checkout, uncommitted work, submodules, listing commands typed beside the
run. What it must leave as it was is compared byte for byte. A model's stand-in will do where no model's judgement is
tested.

A red there holds the push, whatever the tests say, and its scene is kept so that it runs again before every later push.

## 4. Our own tool for our own work

`dssharness` builds, tests, syncs hosts, reads red CI (`read-ci-failures`) and answers questions about the code here too.
What it answers wrongly, slowly or at too great length is a fault of the product, mended there. Look at the disk's room
before a round of builds; `dssharness clean` and `help space` say what goes.

## 5. What our own runs showed

Measured, and the reason for the rules above. Replace a line when a newer measurement says otherwise; never add a belief.

- One question of the graph named every caller of a delete, 31 in 17 files, in 7 seconds; two places a careful reading had
  missed were among the answers.
- In one run of the shipped workflow on this repository, text searches and file views were 77% of the agents' tool calls and
  87% of the text they were given, the graph 4% of the calls. A search gave 11,100 characters on average, `related` 500.
- New text given to a model was 69% of that run's cost on its larger model; what each turn read again was 9% there, and
  far more in long conversations.
- Real runs with agents that write found, in one day, faults that thousands of green tests had not.
