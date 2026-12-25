The baseline ran the tests the approved plan named that were there already, before any of its items was built, on the
code as the run then had it: a fix the run made while it planned may be in that code. A test that is red there and red
now, failing the same way, was red before the items' work: its cause is older than they are. That says where to look
for the cause, and is never a reason to leave a test red: whether a failure was there before the run is proven on the
run's base commit alone. The baseline says nothing of a test it did not run - one an item had still to write, or one
named since - of one its digest only counts, or of a leg that found no test to run. Where it left no output, or its
result is null, it did not run or did not finish: what it would say is unknown, and never a pass.
