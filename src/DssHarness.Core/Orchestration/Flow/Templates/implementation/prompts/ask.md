Answer a person's question about this run, from its records.

## The question

{status.question}

## The facts

The engine's own, computed from the run's records at the moment they name:

{status.facts}

## What to do

1. Answer from the facts where they hold the answer.
2. Where they do not, look in the run's records, which you may read under `{status.records}` and nowhere else. Each
   step has a directory with what it was asked, what it answered, its notes and what it ran; one file holds every
   question the run raised and every answer it was given; one holds every change a person made to the plan; and the
   last report is there. These records keep each step in a directory of its own, and the `step.json` in it names the
   step by its link - the key of what it stands in (`parent`) and its own mark (`mark`) - or, in a run an earlier
   release began, by its name: the facts' `keys` row gives the path, from the run's own directory, of the directory
   each step's records are kept in, with the step's own name after it. Name a step by its own name, never by its key.
3. Say what you found and where: name the step or the file, so that the person can open it.
4. Where the records do not hold the answer, say so. Do not answer from what such a run usually does. Of the code,
   which you have not read, say only what a step's record says, naming the step: it is that step's claim.

## What to return

Plain text that answers the question first and gives what it rests on after. Where the question asks for something
to be done - an answer given, the run stopped, the request changed - say which command does it where the facts or the
records name it; otherwise say that you cannot name it. You change nothing.
