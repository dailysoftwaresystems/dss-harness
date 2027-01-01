# Working method: our own tools first, few turns, a real run

## Contents
- 1. Ask the graph first
- 2. Few turns
- 3. A change is done after a real run
- 4. Our own tool for our own work
- 5. What our own runs showed
- 6. Babysitting a run of our own orchestrator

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

- **A fault is told with its kind, and its kind is looked for everywhere.** One sentence says what kind of fault it is,
  not only where it showed. The graph then names every other place it could stand, in the product and in the tests: a wrong
  test has siblings too. Each place is looked at, and the same fault is mended there in the same change.
- **The change carries the table**, in its hand-over and its review:

  | Place | The same fault? | Mended, or why not | Found by the graph or by text |
  |---|---|---|---|

  A text search serves for what the graph does not read (prompts, YAML, documents, words of a message), and where the graph
  gave no answer, which is said. A reviewer clears no mend without the table, and looks at two or three of its places
  alone. A sibling in somebody else's unfinished work goes to them at once.
- **What a sibling holds up:** the change that brings the fault in or makes it worse. One that was there before is mended
  next, by name, and is never left unsaid.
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

One writer works on one area at a time, and each piece is tried together with the others as soon as it is written, not
at the end.

## 4. Our own tool for our own work

`dssharness` builds, tests, syncs hosts, reads red CI (`read-ci-failures`) and answers questions about the code here too.
What it answers wrongly, slowly or at too great length is a fault of the product, mended there. Look at the disk's room
before a round of builds; `dssharness clean` and `help space` say what goes.

A command that only looks writes nothing, in git directories too, and a test holds it: what a person was told is read only
is taken at its word.

### What an agent is given: tools, their descriptions, prompts

- The need comes from recorded runs: which calls, how much text, which turns were lost. Never from what seems useful.
- Each change is measured alone, old against new, on the same recorded situations: the answer needed is still found, in
  less text or fewer turns. One that shows no gain is taken out again.
- An answer is short first: file, declaration and line. The text of a line comes on asking. What the tool could not see is
  counted and said.
- Better the right answer from whichever tool was chosen than a rule about which to choose.

## 5. What our own runs showed

Measured, and the reason for the rules above. Replace a line when a newer measurement says otherwise; never add a belief.

- One question of the graph named every caller of a delete, 31 in 17 files, in 7 seconds; two places a careful reading had
  missed were among the answers.
- In one run of the shipped workflow on this repository, text searches and file views were 77% of the agents' tool calls and
  87% of the text they were given, the graph 4% of the calls. A search gave 11,100 characters on average, `related` 500.
- New text given to a model was 69% of that run's cost on its larger model; what each turn read again was 9% there, and
  far more in long conversations.
- Real runs with agents that write found, in one day, faults that thousands of green tests had not.

## 6. Babysitting a run of our own orchestrator

This section stands while the orchestrator is being made steady. Small parts that stand on their own are written by a run
of the shipped `implementation` workflow with our own newest build: not always, but whenever it is possible. By hand stay a
mend that holds a push, what is already half written, and, for now, what is surely better by hand.

**The goal: taken together, the run wins over the same work by hand, and it is not considerably slower.** It is no strict
rule for each measure alone: a little slower is fine where the rest is better.

One agent babysits each run. It writes the request, starts the run, answers its questions and watches for a stall, a
repeat and a waste. It never does the run's work, and never goes round a fault of the tool: that is a finding, with the
record that shows it.

Before the start: look whether the part is written already, and name the hand-made piece of about the same size it will be
held against. After the end, one table:

| Measure | What is counted, for the run and for the work by hand |
|---|---|
| Time | Minutes from the request to the finished commit, and where they went: model, builds and tests, graph, waiting |
| Cost | Tokens and money |
| Quality | What a reviewer still finds afterwards: how many findings, and how heavy |
| Back and forth | Questions to the person, review rounds, steps begun again |
| Code quality | The right owner, no second rule, tests that go red without the change, no larger than needed |

- The reviewer judges both pieces without being told which came from the run, wherever that can be done.
- No gain is claimed without both numbers. One run proves one run.
- Where the run clearly loses on a measure, the difference is a fault of the tool. It goes on one list with its size and
  its cause, the largest first. The largest gap of a run is mended at its root before the next larger run, and measured again.
- The result is proven like any other change: tests red without it, a review, and the systems it touches.
