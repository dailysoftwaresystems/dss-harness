Say which file each build of project `{outputs.project}` makes.

The repository is at `{outputs.root}`. The project is of type `{outputs.type}`, at `{outputs.path}` in it.

## What each build directory holds

Every path is from the build directory: the files the build tool says this build makes, and this build wrote.

{outputs.systems}

## What to return

For each system you can show: the file, and the line of the repository that shows it. Leave out a system you cannot.
