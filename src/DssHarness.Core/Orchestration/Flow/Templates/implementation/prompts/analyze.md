Analyse this run's report and bring its pain points.

## The report

This is the engine's own report of the run, computed from its records alone. Every number in it is right: do not
correct it, and add no number it does not hold.

```json
{analysis.report}
```

## The steps' keys

Each step of the run by the path of the directory its records are kept in, from the run's own directory, with its own
name after it:

```text
{analysis.keys}
```

## What to do

1. Read the report whole. Start from its `signals` - the slowest steps, the most expensive, the retries, the
   fallbacks, the waits for room and for a person, the cache shares, what could not be counted - and weigh them
   against the run's `totals` and its times: which of them cost the run enough that a change would have paid. What
   ended each attempt of a step that ran more than once is in `attempts`: an attempt that ended `Stopped` for the
   engine's process ended was cut off with the tool's own process, and nothing in the step failed.
2. Where a cause is open, read the run's records, which you may read under `{analysis.records}` and nowhere else: a
   step's `step.json` and its stored stream say what it did and what it met; `questions.jsonl`, or `questions.json`
   where no `.jsonl` is there - says what was asked and answered: each line after its first is one change, its `put`
   the questions it made or changed, and the newest line that holds a question is the one that stands. These records
   keep each step in a directory of its own, and the `step.json` in it names the step by its link - the key of what it
   stands in (`parent`) and its own mark (`mark`) - or, in a run an earlier release began, by its name: the steps'
   keys above give the path, from the run's own directory, of the directory each step's records are kept in, with the
   step's own name after it, the one the report's rows have. Name a step by its own name, never by its key. Confirm
   what you can; what you cannot, put under `noted` with why.

   What a recommendation names is there too, so look for it nowhere else: `{analysis.records}/definition.json` holds
   each step of the workflow as the run ran it, by the keys the yml spells; `{analysis.config}` is the repository's
   `config.json` as it is now; and in the directory of a step a model worked, `system.md` is its agent's file as it was
   told, `user.md` its prompt filled, `output.json` its answer, `result.json` how its run ended and what it spent, and
   `stream.jsonl` every call it made, in order.
3. Say where the run's time and money went, in three sentences at most, as the summary - in words, with no number of
   your own: the figures are the pain points', in their impacts and their evidence.
4. Name each pain point, ordered by what it cost. Cite every number it rests on from the report: the section
   (`theRun`, `totals`, `steps`, `criticalPath`, `attempts`, `errors`, `people`, `convergence`, `signals`), the row by
   its `id` (a step's instance, an attempt's `<instance>@<attempt>`, a signal's `<kind>#<n>`, a question's id - empty
   where the member sits in the section itself) and the member (a path joined by `.` where it is inside one, as
   `tokens.input`); the tool writes the value from the report. Name its steps by their rows' ids, and write its
   impact as a template with no number of your own: each figure a placeholder naming one of its citations by its place
   in the evidence, `{{1}}` the first, standing apart from any letter, number, currency's sign, `%` or other
   placeholder and from a sign before it, which the tool writes as the cited value with the report's unit - a count with
   what it counts. Its title and cause, and what you note, hold no number of your own. A citation the report does not
   hold, or a number of your own in the summary, a title, a cause, an impact or what you note - outside an id: a word
   that starts with a letter, holds a digit and the report holds, a name of it or a word of its texts whole or a piece
   of one, written as the report writes it, or a path a citation writes - is refused and you are asked again. Where
   the report shows nothing a change would have paid for, name no pain point.
5. Recommend the change, exactly: a configuration key as `config.json` spells it, a workflow key as the yml spells
   it, a prompt's line by its file, a repository fix by what it changes - the values it proposes, never a
   measurement; it is not read. It is the solution that is best for the long term: it removes the cause, and is never a
   workaround. Say how many of a person's working days it takes. Where the cause is not the repository's but the
   request's or the person's waiting, say that instead, with 0 days.
6. Where a sensible quick win exists beside it, give that one too, as what it is: a workaround, with its days and what
   it leaves unsolved. One at most; where none is sensible, `null`, and make none up.

## What to return

The analysis as the schema asks: a summary of three sentences at most, the pain points ordered by what they cost,
and what you noted but could not confirm. No number the report does not hold, no figure in an impact but a
placeholder of one of its citations, no number of your own in the summary, a title, a cause or what you noted, a
recommendation's and a workaround's numbers only the values they propose and the days they take, and no step named that its rows do not name.
