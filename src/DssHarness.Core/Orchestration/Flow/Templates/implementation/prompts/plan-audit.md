Audit this plan before it is built.

## What was asked

{input.request}

Where nothing stands above this line, the run's prioritiser chose the work. Triage's summary of it:
{intake.triage.summary}

Where it chose no work, what the person decided, below, is what was asked.

A plan the request brought, as triage found it: {intake.triage.plan}

A plan given to the run as a file: `{input.plan}`. An empty name means none.

What triage assumed without asking: {intake.triage.assumptions}

What the request itself asks to have refactored, rewritten or created again, by triage: {intake.triage.rebuilds}

What stands in the way, by triage and the prioritiser: {intake.blockers}

What only a person could lift, as it was put to them: {intake.stops}

What the person decided about it: {blocked.text}

An empty list means nothing stood in the way and nobody was asked.

CI. The matrix ran: {ci.matrixRan}; where it did not, CI verified nothing. Red legs: {ci.red}

Where a line says that a step left no output, that thing was not read or did not run in this run: it is unknown, and never a pass.

## The plan

Builders of items at work side by side can list one another's items and send one another a note, by tools the engine gives them: an
item that has its builder tell another's needs nothing more.

Summary: {plan.latest.summary}

The plan's own definition of done: {plan.latest.done}

Built on a plan a person gave (`given`) or made here (`made`): {plan.latest.source}

Departures from the given plan: {plan.latest.departures}

What the planner assumed without asking: {plan.assumptions}

Items:

{run.toAudit}

## The legs this repository declares

Every leg of its configuration, with the system, the processor, the configuration, the sanitizer, the project and the
toolchain it builds: read them here, and not in the configuration's own file.

{orient.legs}

## How the tests are run

The legs this run tests on, each with its test runner, the option a filter is given through, and what the leg leaves
out:

{orient.tests}

This run's affectedFrom is `{input.affectedFrom}`:

{text.affected}

Each unit of an item's tests must mean the same tests on every leg, and name only tests that are there or that the item
writes; an item that names none says in noTests why its change affects no test, and that reason must hold. Each unit in
newTests must be one nothing in the tree answers to yet - one that is there would be left out of the baseline - and
each that is not there yet must be in it, or the baseline looks for tests that are not there. Where a plan update is
under way, below, newTests is no finding: what it was right to name may be written since, an item the change does not
touch keeps its own word for word, and an item given after the baseline may leave it out.

## The issues this repository keeps for later

{orient.issueTools}

## What the recovery is fixing

Every issue that was there before the run that the run has taken is looked up with search_issues, each with its id,
what became of it, its title and where.

{text.fixes}

## The universe this repository declares

{text.closure}

## Where a plan update is under way

{update.cause}

Where the lines above say that none is under way, skip this section. Otherwise this plan replaces one that was
approved, because a person changed something while the run worked. Check also: the plan does all the change asks and
nothing more; what the change does not touch is as it was; each item added, changed or withdrawn has exactly one
piece of that kind, and no other item has one; a piece for work that was built says what is taken back and what
stays; and nothing to be built, done again or taken back is left to a `told` piece.

What the plan says the change does to the scope: {plan.latest.scope}

The work of this run: {update.work}

## What to do

Where an audit read the items before, as said under them, do not audit the plan again from its start. Check first that
each of its findings is closed, in the code as your other checks are: one left open is a finding again, unless the plan
shows it wrong. Then do what follows for what changed since, and for what a change bears on; the rest was audited and
stands as it did, and is read again only where one of these leads you to it.

1. Check the plan's claims about the code, in the code.
2. Check what each item reuses: open each path it names, and see that it is what the item says and can carry what the
   item puts on it.
3. Check what each item creates, by searching the repository yourself for machinery that already does it or a part of
   it. The search the item reports is a claim. A plan that builds what exists, or gives a rule a second owner, does
   not pass.
4. Check what each item replaces against what the request, or a change under way, asks to have rebuilt: exactly
   that, nothing beyond it, and the old one removed.
5. Check that every part of what was asked is in an item, or is named in the summary as left out, with a reason that
   holds.
6. Check each item's definition of done, and the plan's own, against the rule for a definition of done below, the
   run's base commit being `{orient.startCommit}`: every statement one a check can answer - a behaviour and what pins
   it, never prose - and none that the run's other work would break; each item's covering the whole of its
   instructions, and the plan's covering the whole of what was asked. And check the sizing: no item carrying more than
   one builder's cycle of work, and none a sliver that shares a file or a
   class with the work beside it, or needs its result: parts that do not are items of their own, however small, but one
   change made alike at many places is one part.
7. Read each item as its builder will, and each test as someone who wants it to fail.
8. Where a person gave a plan, check their plan against the items and the departures, as your instructions say.
9. Weigh each assumption: is it one a careful colleague would make, or one that should have been a question?
10. Where a person decided something when the run stopped to ask them, check that the plan holds to it.
11. Audit each class, never taking the plan's word for its sites: work through "The search for the kind" below yourself,
    and hold the invariant to its first step - a class named by the method it was seen in leaves the others of its kind
    out. Search the data yourself - the kind, the key,
    the diagnostic, the verb, the literal - the graph's sites first - it joins every place that decides the data, and
    its coverage lines say what it searched by text alone - and your own text search beside it over the whole tree,
    across every tier, format, target and file kind and not only what the graph does not answer, never the plan's
    searches; compare what you find with the plan's site list; judge the universe of each class against the
    repository's closure text above - its schema has it answer every axis the text lists, so what you judge is each
    answer: an axis said not to apply that the code shows the decision ranges over, with what shows it, and an axis
    that leaves out a cell searched whole by you too, every cell of it the universe leaves out named in the one
    finding, so the revision closes the axis at once and no later audit finds more of it; and check that a class with
    one site has searches that prove the home is the only one.

## What to return

The findings; the small gaps; what you could not check; in `tests`, each test you met that comes to an item's change by a way the
choice above does not see and that the item does not name, by the item - it runs with the item's own, and is no
finding by itself; and, for each class you audited, what your closure part found - the sites you
searched out that the plan's site list lacks, and the cells of its universe it leaves out. An empty list of findings
has the plan built as it stands; each of these is a finding that holds it back: a site the plan missed, an axis said not to apply
that the decision ranges over, an axis whose values leave out a cell, an item that patches one site of several, a short
site list, a home that is one of the sites and not the place that decides, and an item that changes a decision and
declares no class.

A gap its builder can close by itself goes to `smallGaps` in place of the findings: the plan says what is built, where
and how it is proven, and what is missing changes none of the three - a wording that could be misread, a line or a
name that is out of date, a cell of a class's universe whose search led you to no site the item lacks. Each is one
entry that begins with the item's name and says what its builder does about it. It is shown to the person who
approves the plan, goes to the builder with it, and the item's review checks that it was closed. A gap in what is
built, in where, or in how it is proven is a finding, and so is one you are in doubt of.

## The search for the kind

{text.kind}

## A definition of done

{text.done}

## A test that cannot run

{text.testsKept}

## Issues that were there before

{text.issuesBefore}
