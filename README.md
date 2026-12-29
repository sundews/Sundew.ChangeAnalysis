# Sundew.ChangeAnalysis

Sundew.ChangeAnalysis analyzes the changes of a C# code base. Its first analysis is test impact analysis: which TUnit tests are impacted by the changes since a git commit?

`sia` reads what a build produces anyway: the assemblies of the projects and their debug information.
So nothing takes part in the compilation and nothing is compiled a second time: build, ask `sia`, run the tests it lists.

```powershell
dotnet build Source/Shop.slnx
sia --assemblies Source/Shop.Tests/bin/Debug/net11.0 --since origin/main
```

```
/Shop.Tests/Shop.Tests/PriceCalculatorTests/GetPrice_Then_ResultShouldBePriceTimesQuantity
```

The tool is built on libraries whose both ends are abstractions, so the analysis itself is not tied to git or to TUnit:
* An `IChangeSource` provides the changes. `Sundew.ChangeAnalysis.Git` implements it for git.
* An `IAssemblyEntryPointProvider` finds the entry points in an assembly. `Sundew.ChangeAnalysis.Impact.TUnit` implements it for TUnit tests.

Both ends are [plugins](#plugins) of `sia`: git and TUnit are part of it, and others are given with `--plugins`.

The second analysis is [the level of a change](#the-level-of-a-change): `sva` says whether the changes since the last release are major, minor or patch changes.
It compares the packages of the build with those of the release (the public API of their assemblies, their frameworks, dependencies and files),
and the changes of the sources since the tag of the release tell what changed without changing the API. It writes the bump that the version needs, `major`, `minor`, `patch` or `none`, for what computes the version.

```powershell
sva --packages artifacts
```

```
major
```

## Packages

| Package | Contains |
| --- | --- |
| `Sundew.ChangeAnalysis.Impact.Tool` | The `sia` .NET tool: lists the TUnit tests of a test project that are impacted by the changes since a git commit. |
| `Sundew.ChangeAnalysis.Versioning.Tool` | The `sva` .NET tool: tells whether the changes since the last release are major, minor or patch changes, from the packages of the build and the changes in git, and checks the versions of the packages against it. |
| `Sundew.ChangeAnalysis` | The core that the analyses share: the abstraction for changes (`IChangeSource`, `ChangeSet`), the contract of a change source plugin, the declarations of a source file and how two versions of it differ (`SourceDeclaration`, `DeclarationChange`), what the debug information of an assembly tells (`DebugInformation`), and the projects of a build output (`BuildOutputReader`). |
| `Sundew.ChangeAnalysis.Impact` | The impact analysis, the abstraction for entry points, the index of a project, which is what the analysis runs on, and what indexes a Roslyn compilation. |
| `Sundew.ChangeAnalysis.Impact.Cecil` | `AssemblyCodeBaseLoader`: loads a code base from the assemblies that a build compiled, and the abstraction for the entry points in them. The contract of an entry point plugin. |
| `Sundew.ChangeAnalysis.Git` | `GitChangeSource`: the delta of one or more commits, of a range of commits or of the working tree. The `git` plugin. |
| `Sundew.ChangeAnalysis.Impact.TUnit` | TUnit tests as entry points: `TUnitAssemblyEntryPointProvider` finds them in assemblies and `TUnitEntryPointProvider` in compilations, and the filters to run them. The `tunit` plugin. |
| `Sundew.ChangeAnalysis.Versioning` | `ApiComparer`: compares the public API of two versions of an assembly as Roslyn symbols and gives each difference its rule, and with it its level: major, minor or patch. `PackageReader` and `PackageComparer`: the same for two versions of a NuGet package, for each of its frameworks, with its dependencies and files. `SourceComparer`: what the changes of the sources mean for the packages that ship them. |

## The sia tool

```powershell
dotnet tool install --global Sundew.ChangeAnalysis.Impact.Tool
```

```
sia --assemblies <directory> [--repository <path>] [--since [<source>#]<value>] [--entry-points <name>[#<value>]] [--plugins <paths>] [--result <file>] [--response-file <file>] [--impact-all <rule>] [--no-config]
```

| Option | |
| --- | --- |
| `--assemblies` | The output directory of a test project after it was built: its assemblies and their debug information. Required. |
| `--repository` | A path inside the repository. Default: the current directory. |
| `--since` | What the changes are relative to. For git, the default source, a commit: a hash, a branch or a tag, also written `git#origin/main`, or one of the forms `commit:` and `tag:`, see [What the changes are](#what-the-changes-are). Default: `HEAD`, which gives what is not committed. |
| `--entry-points` | The plugin that finds the tests, such as `tunit`, and what it is given after a `#`. Default: the one whose test framework is among the assemblies. `tunit#tests.json` gives the tests that the test application discovered, see [Running the impacted tests](#running-the-impacted-tests). |
| `--plugins` | Plugin assemblies, or directories whose assemblies are read, separated by `;`. Can be given more than once. See [Plugins](#plugins). |
| `--result` | Also writes the result to this file as JSON: why each test is impacted, the changed declarations and the filters to run the tests. The file is never counted as a change. |
| `--response-file` | Also writes the options that run the impacted tests in one run to this file, for the test application's `@<file>`. The file is never counted as a change. See [Running the impacted tests](#running-the-impacted-tests). |
| `--impact-all` | A rule that makes every test impacted when a change matches it, besides those of `.sia.json`: `path:<glob>`, `project:<name or path>`, `namespace:<name>` or `unanalyzed`. Can be given more than once. See [When everything is impacted](#when-everything-is-impacted). |
| `--no-config` | The rules of the `.sia.json` file at the root of the repository are not read. |

The impacted tests go to the standard output, one on each line as the filter that selects it, for TUnit its tree node path, and nothing else does. Tests that share a filter, such as the overloads of a test method, share a line, and a filter that selects every test is written alone. A summary and the warnings go to the standard error:

```
Impact analysis: 1 of 2 tests of Shop.Tests are impacted by the changes since origin/main.
```

The exit code is 0 when the analysis ran, whatever it found, and 1 with an error (SIA1001) when it could not run, such as for a commit that is not in the clone.

### What the changes are
The changes are those between the commit and the files that were built, committed or not, because the files on disk are what the assemblies were compiled from.
The commit is compared from where its history and that of the checked out commit part. So `origin/main` gives what the branch changed, whatever has happened on main since, and the hash of an earlier commit of the branch gives what changed after it.
Two other forms say which commit differently. `commit:` and a revision is that commit itself, also when it is not on the history of the checked out commit, such as a release that was made from another branch.
`tag:` and a pattern, such as `tag:v*`, is the latest tag that matches and is on the history of the checked out commit: the tag whose name is the highest version, not the one that was created last.

| When | `--since` |
| --- | --- |
| A branch or a pull request | The branch it will be merged into, such as `origin/main`. |
| A push | The commit before the push, which GitHub Actions has as `${{ github.event.before }}`. |
| Before committing | `HEAD`. |
| Since the last release | `tag:v*`, when releases are tagged like `v1.2.0`. |

The commit has to be in the clone, so a build server must not check out the latest commit only (`fetch-depth: 0` for `actions/checkout`).

### What is found from the output directory
The tool only needs the output directory, because what the build knew is found there and in the repository:
* **The projects** are the assemblies whose debug information names source files that exist, and those that the `.deps.json` of the test project names as projects, also without debug information.
* **The project that was built** is the one whose `.deps.json` is in the directory, or, when a referenced application brought its own, the one whose `.deps.json` names the others.
  It references every project the file names, also one whose code it does not use. Only its tests are listed.
* **A project file** is the one above most of the source files of a project. For a project without debug information it is the one of the repository that has its name.
* **What a build server wrote as `/_/`** in the debug information (`ContinuousIntegrationBuild`) is the root of the repository of `--repository`, which the change source finds.

A project that is built without debug information (`DebugType` `none`) does not say which files are its sources: the tool then warns (SIA1003), and a change of a source file in the directory of that project impacts the project as a whole.

### When everything is impacted
Some changes impact more than the code shows: a build file such as `Directory.Build.props`, the version of the SDK, data that the tests read, or code that is reached through reflection.
Rules say which changes make every test impacted. They are kept in a `.sia.json` file at the root of the repository, and `--impact-all` adds rules on the command line:

```json
{
  "impactAll": {
    "paths": [ "Source/Directory.Build.props", "Source/Directory.Packages.props", "global.json", "eng/**" ],
    "projects": [ "Sundew.Base.Primitives" ],
    "namespaces": [ "Sundew.Base.Reflection" ],
    "unanalyzed": true
  }
}
```

| Rule | Matches when | `--impact-all` |
| --- | --- | --- |
| `paths` | a changed file, on either side of a rename, matches a glob relative to the root of the repository, such as `.editorconfig` or `eng/**`: `**` stands for any directories, `*` for any characters but `/`, and `?` for one of them. Without a root from the change source, `.sia.json` is read from `--repository` and the globs are relative to it | `path:eng/**` |
| `projects` | a file of the project changes: a file that it compiles, its project file, or a file in its directory outside `bin` and `obj` that no project below it has. A member of the project that only a change in another project affects, such as one that a removed override overrode, does not count. A project is named by its assembly, its project file, such as `Shop.csproj`, or the path of its project file relative to the root. A pattern with `*` or `?` names every project that matches it: in a name, such as `Shop.*` or `*.Tests`, `*` stands for any characters; with a `/` it is a glob of the paths of project files, as in `paths`, such as `src/**/*.csproj` | `project:Sundew.Base.Primitives` |
| `namespaces` | a declaration changes whose qualified name is in the namespace or below it; in the name, `*` stands for any characters, so `*.Reflection` matches `Sundew.Base.Reflection.TypeHelper.Get`. The changed declarations are read from the old and new texts of each changed source file of a project, parsed with the language version and the symbols that its debug information names | `namespace:Sundew.Base.Reflection` |
| `unanalyzed` | a file changes that is not a C# source, whose impact is not known | `unanalyzed` |

The rules are checked first, from the changes and what the build output tells: the projects, their project files, and the source files and parse options that their debug information names.
Rules of paths need only the changes, so they are checked before the build output is read, and the others after it, each in the order they are given.
So when a change matches a rule, the tool stops before it loads and indexes the assemblies, which is most of its time after getting the changes.
When the directory has no projects, the tool fails as it does without rules.
The standard output is then the one filter that selects every test in all assemblies, for TUnit `/*/*/*/*`, as a test of the project may have the path of a referenced project, such as a dynamic test whose class is there. The standard error says which rule and which change:

```
Impact analysis: all tests of Shop.Tests are impacted by the changes since origin/main, because Source/Directory.Build.props matches the path rule 'Source/Directory.Build.props' of .sia.json.
```

The result file then has `everything`, with the rule, where it was given and what matched it, `filters` is the filter that selects every test, and `entryPoints` is `null`, as the tests were not found. Without a `.sia.json` file and `--impact-all`, nothing makes every test impacted.
An entry point plugin gives the filter that selects every test with `IEntryPointPlugin.GetFilterOfAll`; for one that does not, the tool loads the assemblies and writes the filter of each test.

### Running the impacted tests
A TUnit test project is an application that takes one `--treenode-filter`, and a filter selects tests of one class exactly.
`--response-file` writes the options that run the impacted tests in one run, which the test application reads with `@<file>`, so the runner does the same whatever is impacted:

```powershell
sia --assemblies Source/Shop.Tests/bin/Debug/net11.0 --since origin/main --response-file impacted.rsp
dotnet Source/Shop.Tests/bin/Debug/net11.0/Shop.Tests.dll @impacted.rsp
```

| Impacted | The response file |
| --- | --- |
| Tests of one class | `--treenode-filter` and the filter that selects exactly them. |
| Tests of several classes | `--treenode-filter` and a filter of the names of their assemblies, namespaces, classes and methods, such as `/Shop.Tests/Shop.Tests/(OrderTests\|ShippingTests)/(Places\|Ships)`, which also selects their methods in the other classes. The standard error says so. |
| Every test | `--treenode-filter /*/*/*/*`, which runs what a run without a filter runs. |
| No test | `--treenode-filter /-/-/-/-` and `--ignore-exit-code 8`: the run selects no test and succeeds, where the test application otherwise fails with exit code 8. |

The tests that the test application discovers make the run exact. Its option `--list-tests json` writes them, each variation of a test with arguments as a test of its own, and `--entry-points tunit#<file>` gives them to the tool:

```powershell
dotnet Source/Shop.Tests/bin/Debug/net11.0/Shop.Tests.dll --list-tests json > tests.json
sia --assemblies Source/Shop.Tests/bin/Debug/net11.0 --since origin/main --entry-points tunit#tests.json --response-file impacted.rsp
dotnet Source/Shop.Tests/bin/Debug/net11.0/Shop.Tests.dll @impacted.rsp
```

The response file then has `--filter-uid` and the identifier of each variation of each impacted test, in quotes when it has spaces.
When an impacted test is not among the discovered tests, the file comes from another build, so the tests are selected by their names as without it, and the standard error names the test. The file is never counted as a change.
A discovered test is one of a test that the analysis found when it has the same namespace, class and method, without the arguments and the arity of the class. Overloads of a test method share their variations.
A discovered test that the analysis does not know, such as one that a test source registers, could be impacted by any change, so it is always run, and the standard error names it. An `[Explicit]` test is not run by its identifier.
Discovering runs the code of the test project that creates its tests, such as data sources, so the file must come from the build that the tool analyzes. Without a response file, the file changes nothing.
The tool deletes the files of `--result` and `--response-file` before it starts, so a run that fails leaves none, and `@impacted.rsp` fails instead of running what an earlier run selected. A plugin whose runner has no response file fails at once with `--response-file`.

Each line of the standard output can also be run on its own:

```powershell
$tests = sia --assemblies Source/Shop.Tests/bin/Debug/net11.0 --since origin/main
foreach ($test in $tests) {
    dotnet Source/Shop.Tests/bin/Debug/net11.0/Shop.Tests.dll --treenode-filter $test
}
```

A filter can select several tests of one class, so the `filters` of the result file need one run for each test class instead:

```powershell
sia --assemblies Source/Shop.Tests/bin/Debug/net11.0 --since origin/main --result impact.json
foreach ($filter in (Get-Content impact.json | ConvertFrom-Json).filters) {
    dotnet Source/Shop.Tests/bin/Debug/net11.0/Shop.Tests.dll --treenode-filter $filter
}
```

A changed file that is not a C# source, such as `Directory.Build.props` or a data file, is a warning: what it impacts is not known, so whether to run all tests then is up to the caller.

### The result file

```json
{
  "assembly": "Shop.Tests",
  "since": "origin/main",
  "entryPoints": 2,
  "impactedEntryPoints": [
    {
      "name": "Shop.Tests.PriceCalculatorTests.GetPrice_Then_ResultShouldBePriceTimesQuantity",
      "kind": "TUnit",
      "assembly": "Shop.Tests",
      "symbol": "M:Shop.Tests.PriceCalculatorTests.GetPrice_Then_ResultShouldBePriceTimesQuantity",
      "filter": "/Shop.Tests/Shop.Tests/PriceCalculatorTests/GetPrice_Then_ResultShouldBePriceTimesQuantity",
      "path": [
        { "symbol": "Shop.Tests.PriceCalculatorTests.GetPrice_Then_ResultShouldBePriceTimesQuantity()", "kind": "Method", "cause": "Reference" },
        { "symbol": "Shop.PriceCalculator.GetPrice(decimal, int)", "kind": "Method", "cause": "Reference" },
        { "symbol": "Shop.IDiscountPolicy.Apply(decimal)", "kind": "Method", "cause": "Implementation" },
        { "symbol": "Shop.SeasonalDiscountPolicy.Apply(decimal)", "kind": "Method", "cause": "Changed", "change": "Modified", "file": "/repo/Source/Shop/SeasonalDiscountPolicy.cs" }
      ]
    }
  ],
  "filters": [
    "/Shop.Tests/Shop.Tests/PriceCalculatorTests/GetPrice_Then_ResultShouldBePriceTimesQuantity"
  ],
  "affectedSymbols": [
    { "symbol": "Shop.SeasonalDiscountPolicy.Apply(decimal)", "kind": "Method", "change": "Modified", "file": "/repo/Source/Shop/SeasonalDiscountPolicy.cs" }
  ],
  "unanalyzedChanges": []
}
```

* `impactedEntryPoints`: the impacted tests, each with the `filter` that selects it and the `path` that leads from it to a change.
* `entryPoints`: the number of tests of the project, or `null` when a rule made every test impacted and the tests were not found.
* `filters`: the fewest filters that together select the impacted tests, one for each run. For TUnit that is one for each test class, because a filter cannot select tests of two classes, or only the filter that selects every test when an impacted test has it.
* `affectedSymbols`: the classes, methods and other members that the changes affect directly.
* `unanalyzedChanges`: the changed files that are not sources of the test project or of the projects it references, see [What is not analyzed](#what-is-not-analyzed).

### Plugins
`sia` has two kinds of plugin: a change source, which says what the changes are, and an entry point plugin, which finds the tests and says how each one is run.
`git` and `tunit` are part of the tool and are declared the same way as any other plugin.

| Option | Chooses |
| --- | --- |
| `--since <scheme>#<value>` | The change source whose scheme comes before the first `#`, which is given the rest. A value without `#` is a git revision; a git revision that has a `#` is written `git#feature#1`. |
| `--entry-points <name>[#<value>]` | The entry point plugin, and what it is given after the first `#`, such as `tunit#tests.json`. A plugin that takes nothing fails when it is given a value. Without a name, as in `#tests.json`, the plugin whose framework assembly is in the `--assemblies` directory, such as `TUnit.Core.dll` for `tunit`. When none or more than one applies, the tool fails and asks for one, because each line of the output is a filter of the runner of one kind of test. |

```powershell
sia --assemblies Source/Shop.Tests/bin/Debug/net11.0 --plugins tools/sia-plugins --since svn#1234 --entry-points tunit
```

`--plugins` takes plugin assemblies and directories. The assemblies of a directory are read, but not those of its subdirectories.
A plugin is built with copies of the assemblies of the tool that it references, such as `Sundew.ChangeAnalysis.Impact.dll`; those are skipped, and the plugin is given the tool's.

A plugin is a class library for .NET 10 that references `Sundew.ChangeAnalysis` for a change source and `Sundew.ChangeAnalysis.Impact.Cecil` for entry points, and declares its plugins with assembly attributes:

```csharp
[assembly: ChangeSourcePlugin("svn", typeof(SvnChangeSourcePlugin))]
[assembly: EntryPointPlugin("commands", typeof(ConsoleCommandPlugin), "Commands.Abstractions")]
```

* `IChangeSourcePlugin.Create(value, path)` creates the `IChangeSource` from what follows the `#` and from `--repository`, and `GetRootDirectory(path)` gives the root of the repository, which a build server writes as `/_/`.
* `IEntryPointPlugin` pairs an `IAssemblyEntryPointProvider` with the `IEntryPointProvider` of the same kind (see [Extending](#extending)), and gives the filter that runs an entry point (`GetFilter`), the fewest filters that run several (`GetFilters`), the filter that runs all (`GetFilterOfAll`), and the options of one run for `--response-file` (`GetRunOptions`). `Create` makes the plugin for the value after the `#` of `--entry-points`.
  The third argument of `EntryPointPlugin` is the assembly whose presence among the assemblies makes the plugin apply.

**What runs.** A plugin runs with the rights of the tool, so `--plugins` must only name assemblies that you would run yourself:
* Plugins are only loaded from the paths of `--plugins`: not from the current directory, the `--assemblies` directory or a file of the repository.
  So a build server job that analyzes the output of a build of a pull request, with more rights than that build had, only reads it: a plugin that the pull request put there is not loaded.
* The attributes of an assembly are read without loading it. Only the plugins that are chosen are loaded and created, so no code of a plugin that is not used runs.
* A plugin is loaded in a context of its own, so that its dependencies do not clash with those of the tool or of other plugins. That is not a sandbox: .NET has none for code it loads.
  Its dependencies come from its `.deps.json` and its directory, apart from the assemblies that the tool has, which are the tool's.
* The git plugin looks for the git executable in the directories of the `PATH` and never in the current directory, where .NET would otherwise look first on Windows.

## Using the analysis from code
The assemblies that a build compiled can be analyzed by any program, with any changes:

```csharp
using Sundew.ChangeAnalysis.Git;
using Sundew.ChangeAnalysis.Impact;
using Sundew.ChangeAnalysis.Impact.Cecil;
using Sundew.ChangeAnalysis.Impact.TUnit;

// The output directory of a test project has its assembly and those of the projects it references.
var loadResult = await AssemblyCodeBaseLoader.LoadAsync("Source/Shop.Tests/bin/Debug/net11.0", [new TUnitAssemblyEntryPointProvider()]);
if (!loadResult.TryGet(out var codeBase, out var loadError))
{
    Console.Error.WriteLine(loadError.Message);
    return 1;
}

// What the branch changed since it left main, committed or not.
var changeSource = new GitChangeSource(".", new GitWorkingTree("origin/main", SinceMergeBase: true));

var analyzer = new ImpactAnalyzer(new TUnitEntryPointProvider());
var result = await analyzer.AnalyzeAsync(changeSource, codeBase.CodeBaseIndex);
if (!result.TryGet(out var analysis, out var changeError))
{
    Console.Error.WriteLine(changeError.Message);
    return 1;
}

foreach (var affectedSymbol in analysis.AffectedSymbols)
{
    Console.WriteLine($"{affectedSymbol.Change} {affectedSymbol.Symbol.Kind}: {affectedSymbol.Symbol.Name}");
}

foreach (var impactedTest in analysis.ImpactedEntryPoints)
{
    Console.WriteLine(impactedTest.EntryPoint.Name);
}

return 0;
```

The result contains:
* `AffectedSymbols`: the classes, methods and other members that the changes affect directly.
* `ImpactedEntryPoints`: the entry points that can reach an affected symbol, each with the `Path` that leads from it to a change.
* `EntryPoints`: all entry points of the code base. The ones that are not impacted are those the changes cannot reach.
* `UnanalyzedChanges`: the changes that could not be related to the code base, see [What is not analyzed](#what-is-not-analyzed).

### Which assemblies are loaded
Without options the projects and the project that was built are found the way the tool finds them, see [What is found from the output directory](#what-is-found-from-the-output-directory),
and `AssemblyCodeBase.RootAssemblyName` says which project that was.
`AssemblyLoadOptions` says it instead, for a layout where that does not hold, or where the program knows more, such as one that runs as part of a build:

```csharp
var options = new AssemblyLoadOptions
{
    // The projects, so that it does not depend on their source files being found, and the project that references all of them.
    Projects = [new AssemblyProject("Shop.Tests", "Source/Shop.Tests/Shop.Tests.csproj"), new AssemblyProject("Shop", "Source/Shop/Shop.csproj")],
    RootAssemblyName = "Shop.Tests",

    // The directory that a build server wrote as /_/ in the debug information.
    SourceRoots = [SourceRoot.ForRepository(repositoryPath)],
};
```

`SourceRoot` is in the namespace `Sundew.ChangeAnalysis.BuildOutput`.
`AssemblyCodeBase.Diagnostics` says what was found that makes the analysis less precise, such as a project without debug information.

### Why a test is impacted
The path of an impacted entry point tells why it is impacted. Each step is a symbol and how it leads to the next one:

```csharp
foreach (var step in impactedTest.Path)
{
    Console.WriteLine($"{step.Symbol.Name} ({step.Cause.GetType().Name})");
}
```

```
Shop.Tests.PriceCalculatorTests.GetPrice_Then_ResultShouldBePriceTimesQuantity() (Reference)
Shop.PriceCalculator.GetPrice(decimal, int) (Reference)
Shop.IDiscountPolicy.Apply(decimal) (Implementation)
Shop.SeasonalDiscountPolicy.Apply(decimal) (Changed)
```

`ImpactCause` is a closed record, so a switch expression over it is checked by the compiler:

| Cause | The symbol... |
| --- | --- |
| `Changed` | is affected by a change itself. It ends the path. |
| `Reference` | references the next symbol: calls it, reads or writes it, creates it, derives from it or uses it as a type. |
| `Implementation` | is an interface member or a member that can be overridden, and the next symbol implements or overrides it. |
| `Member` | is a type or a project, and the next symbol is a member of it that runs without being called by the code base, such as a constructor. |
| `Dependency` | is an entry point, and the next symbol is something its provider says it depends on, or its project. |

### The filters of the impacted TUnit tests
A `TUnitTest` knows the filter that selects it. `TUnitTreeNodeFilter.Create` combines the tests into a filter per test class:

```csharp
var tests = analysis.ImpactedEntryPoints.Select(x => x.EntryPoint).OfType<TUnitTest>();
foreach (var filter in TUnitTreeNodeFilter.Create(tests))
{
    Console.WriteLine($"{filter.AssemblyName}: {filter.Filter}");
}
```

```
Shop.Tests: /Shop.Tests/Shop.Tests/PriceCalculatorTests/(GetPrice_Then_ResultShouldBePriceTimesQuantity|GetTax_Then_ResultShouldBeAQuarterOfThePrice)
```

## Changes from git
`GitChangeSource` runs the git command line. What it gets is selected by a `GitChangeSelection`, a union of:

| Selection | Changes |
| --- | --- |
| `new GitWorkingTree()` | What is not committed, staged or not, including untracked files. |
| `new GitWorkingTree("origin/main", SinceMergeBase: true)` | What a branch changed since it left the other branch, committed or not. |
| `new GitCommit("HEAD")` | What a single commit changed compared to its first parent. |
| `new GitCommitRange("v1.0", "HEAD")` | What the commits after the first revision up to the second one changed altogether. |
| `new GitCommitRange("origin/main", FromMergeBase: true)` | What the commits of a branch changed since it left the other branch. |
| `new GitWorkingTreeSinceTag("v*")` | What changed since the latest tag that matches the pattern, such as the last release, committed or not. The tags of prereleases, whose version is followed by a `-`, such as `v.2.0.0-beta.1`, are passed over unless `SkipPrereleases` is `false`. What follows a `+` is build metadata, and a date such as `release-2024-05-01` is no version. |

Several selections are added up, so the changes of individual commits can be analyzed together:

```csharp
var changeSource = new GitChangeSource(repositoryPath, new GitCommit("4f2a91c"), new GitCommit("9d03b7e"));
```

A change carries the text of the file before and after it, which is read from the objects of the repository, for C# sources and MSBuild files (`.csproj`, `.props`, `.targets` and the like, `GitChangeSourceOptions.TextFileExtensions`). Other files only have their path. The commits therefore do not have to be the ones that are checked out.
The assemblies describe the files as they were built, though, so the changes of the working tree are the ones that fit them exactly.
The git executable is looked for in the directories of the `PATH` only (`GitChangeSourceOptions.GitExecutable` can give its path).
The `ChangeSet` says what its changes are relative to: its `Bases` have the commit that each selection starts from, and the name it was asked for or found by, such as the tag of the release.
When the changes cannot be determined, the result is a `GitError`, a closed record of `GitNotFound`, `NotARepository`, `UnknownRevision`, `MissingHistory` (a shallow clone), `NoMatchingTag`, `OnlyPrereleaseTags` and `CommandFailed`.
A file that is renamed to another extension has the text it had, so a source file that is renamed to one that is not compiled shows what was taken out.

## Changes of declarations
What a change of a file means is told by its declarations, not by its lines. `DeclarationChange.Compare` gives the declarations that two versions of a source file do not share:

```csharp
foreach (var change in DeclarationChange.Compare(oldText, text, CSharpParseOptions.Default))
{
    Console.WriteLine(change switch
    {
        AddedDeclaration added => $"Added {added.Declaration.Kind} {added.Declaration.Name} at line {added.Declaration.Line}",
        ModifiedDeclaration modified => $"Modified {modified.Declaration.Kind} {modified.Declaration.Name} at line {modified.Declaration.Line}",
        RemovedDeclaration removed => $"Removed {removed.Declaration.Kind} {removed.Declaration.Name}, which was at line {removed.Declaration.Line}",
    });
}
```

A declaration is a member, what a type declares outside of its members, or what a file has outside of its types: its using directives, its assembly attributes and its top level statements.
It is identified by its names and has changed when its tokens have, so whitespace, comments and the place of a declaration in its file make no difference.
The parse options are those of the project of the file, so that code that a directive disables for the project does not count.

## The sva tool

```powershell
dotnet tool install --global Sundew.ChangeAnalysis.Versioning.Tool
```

```
sva --packages <path> [--projects <path>] [--since [<source>#]<value>] [--base-version <version>] [--repository <path>] [--baseline <path>] [--base <kind>] [--plugins <paths>] [--below-one <mode>] [--max-bump <bump>] [--result <file>]
sva --projects <path> [--since [<source>#]<value>] [--base-version <version>] [--base <kind>] [--repository <path>] [--plugins <paths>] [--below-one <mode>] [--max-bump <bump>] [--result <file>]
```

| Option | |
| --- | --- |
| `--packages` | The packages to compare: a `.nupkg` file, a folder of `.nupkg` files such as the output of `dotnet pack`, or the folder of an extracted package. The symbol package (`.snupkg`) beside a `.nupkg` file is read for its debug information. The files that are read are not changes of the sources, wherever they are. At least one of `--packages` and `--projects` is required. |
| `--projects` | The projects of the repository: a solution (`.slnx` or `.sln`), a project file (`.csproj`, `.fsproj` or `.vbproj`), or a folder, whose project files below it are taken, except in `bin`, `obj` and hidden folders. Without `--packages`, the bump is [predicted from the projects](#predicting-the-bump-before-the-build) before the build; with it, a package that the base packed and no project packs any more [was removed](#a-package-that-was-removed) (MA51), and a packed project without a package among `--packages` gives a warning. `--baseline` is only for packages, and without `--packages`, `--base` says what the public API is compared with. |
| `--since` | What the changes are relative to, for the change source named before the `#`. Default: `tag:v.*`, the last release. `git`, the default source, takes `tag:<pattern>`, the latest tag that matches on the history of the checked out commit and is not a prerelease; `commit:<revision>`, that commit; or a revision, where its history and that of the checked out commit part. The version in the name of a tag, from its first number that is followed by a dot, such as `17.0.0` in `v.17.0.0` or `1.0.0` in `Http2-v1.0.0`, is that of the release. A revision such as `HEAD~1` names no release. |
| `--repository` | A path inside the repository that the packages were built from, also through a symbolic link. Default: the current directory. |
| `--baseline` | The packages that consumers have, in the same forms as `--packages`. Default: the packages of the version of the tag, see [Where the release comes from](#where-the-release-comes-from). Without `--since`, only the packages are compared and git plays no part. A package of the global packages folder, such as `~/.nuget/packages/shop/1.4.0`, is the folder of an extracted package. |
| `--base` | What the packages are compared with when `--baseline` is not given: `release`, the packages of the version in the name of the base, or `sources`, the sources as they were at the base, see [Without a release](#without-a-release-the-source-base). Default: `release` when the name of the base has a version, `sources` otherwise. With `--projects` and without `--packages`, what the public API that is [predicted](#predicting-the-bump-before-the-build) is compared with: `release`, the default, the packages of the release, or `sources`, the projects at the base, [restored and compiled](#comparing-with-the-sources-of-the-base) as the projects are, so that no package of the release is needed. |
| `--base-version` | The version that the base of `--since` was released as, which replaces the version in its name: for a base that a commit names, `--since commit:<sha>`, whose name has no version, such as the release that [`vnr prepare`](#where-the-release-comes-from) finds. It is then compared as a release, with the packages of that version, as the tag of the release would be, unless `--base sources` is given; and it is the `baseVersion` of the result. A value that is not a version is an error (SVA1001), and a blank value, such as the empty output of an earlier step, is the same as none. It cannot be given with `--baseline`. |
| `--plugins` | Plugin assemblies, or directories whose assemblies are read, separated by `;`, for another change source than git, as for [`sia`](#plugins). |
| `--below-one` | What a version below 1.0 needs, by the version of the package: `shifted`, the default, one level less, so that a major change needs a minor bump; `strict`, the same as from 1.0. |
| `--max-bump` | The highest bump that the changes may need: `none`, `patch`, `minor` or `major`, such as `patch` for a [hotfix](#one-build-in-ci), which can only be a patch. A bump above it is written to the standard output, its findings to the standard error and the result to its file as usual, with `maxBump` and `bumpAllowed` `false`; then an error (SVA1002) names the bump, the maximum and what raised the bump above it, and the exit code is 2. The maximum is compared with the bump, which is one level less than the changes below 1.0 unless `--below-one strict` is given. A value that is not a bump is an error (SVA1001), and a blank value, such as the empty output of an earlier step, sets no maximum: any bump is allowed, unlike `none`, which allows no bump. |
| `--result` | Also writes the result to this file as JSON: the bump, and the level and the findings of each package with their files and lines. |

The packages are paired by id, and each package is compared with its baseline. The bump that the version needs goes to the standard output on its own, `major`, `minor`, `patch` or `none`, and nothing else does,
so that what computes the version, such as a build step, can use it as it is. It is the highest bump of all packages, and at least the one that a minor change needs when a package was added to them (MI21), because the packages of a repository share their version,
and it is the level of the changes, one level less below 1.0 unless `--below-one strict` is given. The findings go to the standard error, with the file and the line of the declaration they are about when the changes of the sources say so:

```
The changes since v.1.4.0 (9d0e8b1): 4 changed files.
Shop 2.0.0 against 1.4.0: major changes.
  MA18 major: The method 'Shop.Order.Cancel()' was removed. (Shop.dll, net10.0, netstandard2.0) at Source/Shop/Order.cs(31) before the change
  MI01 minor: The framework net11.0 was added.
  PA01 patch: The method 'Shop.Order.Send' changed, and the public API shows no difference for it. (Shop.dll, net10.0, netstandard2.0) at Source/Shop/Order.cs(18)
  PA07 patch: The file 'README.md' was changed.
1 changed file is not shipped by any of the packages, which is no change (NO02): Source/Shop.Tests/OrderFixture.cs.
Versioning: the changes are major and need a major bump, from 1 package compared with the baseline.
```

A package without a package in the baseline is a first release: it has no level of its own. Next to packages that were released before, which share their version with it, it is a minor change of the repository (MI21), because the release has more than the last one.
That takes knowing that it is new: from the changes of the sources, or from a release whose packages are found, which it is not among. A package that is only missing from a baseline that is given, without `--since`, may be one that was not given, so it has no level.
When no package has a baseline, nothing is written to the standard output.
The exit code is 0 when the comparison ran, 1 with an error (SVA1001) when it could not run or its result could not be written, such as for a path that does not exist, a NuGet.Config file that is not valid, or a release whose packages are not found,
and 2 with an error (SVA1002) when the comparison ran and the changes need a bump above `--max-bump`, such as a minor change in a hotfix:
```
Versioning: the changes are minor and need a minor bump, from 1 package compared with its project at the base.
minor
Sundew.ChangeAnalysis.Versioning : error SVA1002: The changes need a minor bump, and --max-bump patch allows at most a patch bump: MI03 Shop at Source/Shop/Customer.cs(3): The class 'Shop.Customer' was added.
```
The error lists the findings whose bump is above the maximum, with their lines, which are lines of the file before the change for what a change removed, the added (MI21) and removed (MA51) packages that are, and in a prediction the versions that projects declare above it, five of them and how many more there are.
`sva` tells the bump, and what sets the version applies it. The versions of the packages only tell a version below 1.0, a dependency on a package of the same release that follows its version (NO03),
and the version that the build of a tool writes into its `.deps.json`.

### Where the release comes from
The base of the changes is the latest release tag, `v.` and the version by default, so a repository that is released needs no option. The version in its name says which packages consumers have,
and each of them is looked for in the global packages folder and then in the NuGet sources that a restore of its projects uses: those of the NuGet.Config files in the directory of the project and above it, package source mapping included.
A package that the release did not have is told by its projects having been added since: their project files were added, and no file in their directories was there at the release.
A package that no source has any version of, and whose project was not there at the release, such as one without assemblies, is taken to be new as well, and a warning says so.
Any other package that is not found is an error, so that a release that cannot be compared does not pass the check.
A build on a build server that fetches only the latest commit has no tags: `actions/checkout` needs `fetch-depth: 0`.

A tag is only a name, though: it is written after the release, so a run that starts before it is written finds the release before, and a tag that is moved or missing moves the base.
With Versioneer giving the versions, the release comes from it instead. Versioneer records the commit of each version that it gives. On a stable stage, `vnr prepare` takes the lease of the package, so that one release of it is versioned at a time,
and then finds the highest stable version of the package whose commit is on the history of the checked out commit, or the latest `v.*` tag on that history for a version without a commit.
It prints the lease, that version and its commit, which are empty before the first release, and `sva` is given them as `--since commit:<sha> --base-version <version>`.
`vnr conclude` then applies the bump to exactly that version and ends the lease, see [One build in CI](#one-build-in-ci); the packages of that version are looked for as above, as for the tag, unless the API is compared with the sources of the base:
```powershell
sva --projects Source/Shop.slnx --since commit:9d0e8b1f3c5a7e2d4b6f8a0c1e3d5f7a9b2c4d6e --base-version 1.4.0 --base sources
```
`vnr prepare` needs the whole history as well, and fails on a shallow clone. Without Versioneer, the release tag stays the base, and `spt version --base` of Sundew.Packaging applies the bump to its version.

### Without a release: the source base
A pull request, uncommitted work or a repository before its first release has no packages to compare with, such as for `--since origin/main`. Then the packages are compared with their own sources as they were at the base.
The debug information of each assembly records how the compiler was run: its source files, the text of what generators added, its options, and the assemblies it was compiled against, each by the id of its module.
The sources are compiled twice with those options and references, as they are and with the changes undone, and the public APIs of the two compilations are compared with the same rules as packages are:
```
sva --packages artifacts --since origin/main
```
```
The changes since origin/main (5c1d2e7): 2 changed files.
Shop 1.5.0 against the sources of origin/main (5c1d2e7): major changes.
  MA18 major: The method 'Shop.Order.Cancel()' was removed. (Shop.dll, net10.0) at Source/Shop/Order.cs(31) before the change
```
The assemblies that were compiled against are found by the ids of their modules in the reference packs of the .NET installation and in the packages and projects that the restore of each project resolved, as its `obj/project.assets.json` lists them, so the comparison runs where the packages were built.
An assembly whose sources did not change is not compiled. `--base sources` compares with the sources of a release as well.
What a source base does not see:
* **Frameworks, dependencies and packed files**, which only the packages have.
* **Code that generators wrote** is that of the current build on both sides, so a change that only shows in it, such as one of the generator itself, is not seen, and a warning says so when a project or build file changed.
* **The name and the strong name of an assembly**, which the debug information does not record.

### The changes of the sources
The debug information of an assembly names the source files it was compiled from, and `dotnet pack` puts it in a symbol package beside each package when `IncludeSymbols` and `SymbolPackageFormat` `snupkg` are set, or it is embedded with `DebugType` `embedded`.
A changed file belongs to the assemblies whose debug information names it, or that the project in its directory builds, which is what a file that was deleted has. Its two versions are compared by their declarations, with the preprocessor symbols of each framework:
* **A declaration that changed** and for which the public API shows no difference is a patch change: its body (PA01), something that is not public API that was added or removed (PA02), or the using directives (PA10).
  A finding of the public API is given the line of the declaration it is about instead, and the members that were added or removed with a type that was added or removed are part of the finding of the type.
  A declaration that moved to another file of the assembly is written differently (PA04), or changed when its tokens changed as well.
* **A file that moved to another project** left the assembly of the one and joined that of the other: its declarations were removed from the one and added to the other.
* **A file whose text is not known** on a side of the change, such as one that a change source plugin gives without it, is a patch change (PA02), and a warning says that it is not analyzed.
* **A file whose declarations did not change**, because only whitespace, comments or code that the preprocessor symbols leave out changed, is no change (NO01).
* **The project file and the build files** that a shipped project is built with, `.props` and `.targets` files in its directory or above it, are a patch change (PA09), and a warning says that what they change besides what the packages show is not analyzed.
  One in which only comments or whitespace changed, so its elements are the same, is no change (NO01).
  A build file in a directory that no project is in, such as `eng/Versions.props`, is taken to be imported by all shipped projects. One in the directory of a project, such as `build/Shop.targets`, belongs to that project, and one for projects that no package ships is no change (NO02).
* **Resources** (`.resx`) of a shipped project are a patch change (PA10).
* **Files that a package packs**, such as a README of the repository, are those with the content of a file of the package. Against a release they are compared as files of the package (PA07), and against the sources they are a patch change of the package (PA07).
* **Other files in the directory of a shipped project**, such as data files that the build reads or copies, are a patch change (PA11), and a warning says that what they change is not analyzed.
* **A directory with the sources of a shipped assembly that changed as a whole**, such as a submodule whose commit changed, is a patch change (PA11) that is not analyzed.
* **Files that no package ships**, such as tests, samples and the files of the repository, are no change (NO02).

A .NET tool has the debug information of its assemblies in `tools/`, so the changes of its sources are found like those of a library. Its API is no contract, though, so they are patch changes,
and its command line is not compared, see [What is compared](#what-is-compared).
A tool is new by the assemblies that its commands run, as its `DotnetToolSettings.xml` names them, not by the assemblies of the repository that it brings along.

An assembly without debug information is taken to be built from the files in the directory of its project, which is found by the name of the assembly, and a warning says so.

### What is compared
For each target framework of either version, the assemblies that code for that framework compiles against in the baseline are compared with those it compiles against now, the ones in `ref/` when the package has them and in `lib/` otherwise.
So a framework that is replaced by a compatible one, such as `net8.0` by `netstandard2.0`, is compared with the one that replaced it, and a member that only the replaced framework had is reported as removed.
* **Frameworks.** A framework that no framework of the package is compatible with any more is a major change (MA01). A framework that is added is a minor one (MI01).
* **Assemblies** are paired by their file names. One that is removed is a major change (MA02), one that is added counts as the types it adds (MI03).
* **The public API** of each pair of assemblies is compared as [the level of a change](#the-level-of-a-change) describes. A finding for several frameworks is one finding that names them.
* **Dependencies**, those of the group of the nearest framework, including the shared frameworks of `frameworkReferences`.
  A dependency whose types are in the public API and that is raised to a new major version has its two versions compared as well: it is a major change (MA04) when the public API of the dependency has major changes, or when either version is not found,
  because code that uses those types compiles against the new major version. A major version that follows something else than the API, such as the version of .NET for Microsoft.Bcl.AsyncInterfaces, is then no major change.
  Other dependencies that are added, removed, lowered or raised to a new major version are minor changes (MI02), and one that is raised within its major version is a patch change (PA08), as is any change of a dependency that only the build uses.
  A dependency on another package of the same release, which shares the version, and that is raised from the version of the base to the new version within its major version, is no change (NO03): it follows the version and tells nothing of its own.
  A dependency that is raised to a new major version and is not a major change gives a warning: a consumer that uses it as well gets that version.
* **Other files and the metadata**, such as the README, the documentation files and the description, are compared by their content: a difference is a patch change (PA07). The commit of the repository is not compared, because it differs in every build.
  What differs between two builds of the same sources is not a difference: the line endings of text files other than scripts, the order of the members of a documentation file,
  and the versions of the projects of a tool in its `.deps.json`, where a raised dependency still shows.
  The assemblies of a tool that its build compiled differ in every build: when the changes of the sources are compared as well, they tell what changed in the assemblies whose debug information names sources in the repository,
  and those assemblies, with their debug information and satellite assemblies, are not compared as files. Other assemblies of a tool are, and without the changes of the sources, such as with `--baseline` alone, all are, so every release of a tool is a patch change.

The assemblies of the dependencies tell their types apart. They are looked for among the packages on the same side, so that the packages of a repository find each other, in the global packages folder, `NUGET_PACKAGES` or `~/.nuget/packages`,
and, unless only packages are compared, in the NuGet sources of the repository. A type of a dependency that is not found is compared by its name, and the dependency is taken to have one assembly of its id.
The framework is the one that `sva` runs on, so a type that only a newer framework has is compared by its name as well.

What a package has besides its API is not compared: the command line of a .NET tool, the properties, items and targets of MSBuild files, and the diagnostics and the generated code of analyzers.
A warning (SVA1003) names them, and their level is your call. The bodies of members are not compared either, because the assemblies of two builds always differ: the changes of the sources tell a patch change from none,
and without them, with `--baseline` alone, a package base cannot.

### The bump
The bump is the least that the changes need. A bump above it is always allowed, and that is how a change of behavior is expressed, which the comparison cannot see.
Below 1.0, Semantic Versioning allows anything, and by default a major change needs a minor bump and a minor change a patch bump.

### A package that was removed
A package that the release had and that the repository does not pack any more was removed: its project was deleted, made not packable (`IsPackable` false, or a test project), or packs another id now.
Its consumers get no new version of it, and the packages that share the version with it lose one, so it is a major change of the repository (MA51), one level less below 1.0 unless `--below-one strict` is given.
That takes the projects: with `--projects`, they are evaluated as they are and as they were at the base, see below, and a package of the base that no project packs now and that `--packages` does not have was removed.
With `--baseline` and without `--since`, there is no base to evaluate, so a package of the baseline that neither `--packages` has nor a project packs is the one that was removed.

### Predicting the bump before the build
With `--projects` and without `--packages`, `sva` tells the bump before anything is built, so that the build is given its version and runs once. The projects must be restored first, as a build restores them:

```powershell
dotnet restore Source/Shop.slnx
sva --projects Source/Shop.slnx --result prediction.json
```

```
The changes since v.1.4.0 (9d0e8b1): 2 changed files.
Shop against its project at v.1.4.0 (9d0e8b1) and its public API against Shop 1.4.0: major changes.
  MA18 major: The method 'Shop.Order.Cancel()' was removed. (Shop.dll, net10.0) at Source/Shop/Order.cs(31) before the change
  PA01 patch: The method 'Shop.Order.Send' changed, and the public API shows no difference for it. (Shop.dll, net10.0) at Source/Shop/Order.cs(18)
Versioning: the changes are major and need a major bump, from 1 package compared with its project at the base.
major
```

How it works:
* **The projects are evaluated, not built.** MSBuild reads each project with `dotnet msbuild <project> -getProperty:... -getItem:...` in the `Release` configuration, without a restore and without the files that a restore writes into `obj`,
  in the directory of the project, several at a time. A project that targets several frameworks is evaluated for each of them as well, and the projects that a packed project references are evaluated for their package ids.
  A project that MSBuild cannot evaluate fails the run (SVA1001) with its output, because a bump from a part of the projects could be too low.
* **The base is a copy.** The files of the repository at the base of `--since`, the latest release tag by default, are written into a temporary folder with `git archive` and evaluated there; the folder is deleted afterwards.
  The copy is evaluated with the SDK that the repository chooses now: its `global.json` files replace those of the base, and a `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props` or `global.json` that MSBuild finds above the repository, and every `NuGet.Config` above it, which NuGet merges, is copied as many folders above the copy as it is above the repository.
  A warning says so, as it does when the repository has submodules, which the copy does not have, or files marked `export-ignore`. A change source plugin gives the files of its base by implementing `ITreeSource`, and without it `--projects` is an error.
  The projects at the base are found by the same path. A solution that was not there, but in the other format, such as `Shop.sln` for `Shop.slnx`, is that solution.
  Otherwise, such as for a solution that was added since, the projects at the base are those of the path now that were there then, by their paths, which a warning says:
  which other projects the base packed is then not known, and none of them is counted as removed.
  Without a release tag, every packed project is a first release, and nothing is written to the standard output.
* **Each packed project is a package** as `dotnet pack` would make it: its `PackageId`, its frameworks, the dependencies of each framework
  (package references with their versions, Central Package Management and `VersionOverride` included, without those whose assets are all private and those that the framework prunes, as the SDK tells for .NET 10 and later;
  references to packed projects at the version that the packages share; and framework references),
  the files that it packs with their paths in the package and their content, and the metadata of its manifest.
  Both sides have the version of the release, so that the packages of the repository that depend on each other compare equal.
  A test project is not packed: one that sets `IsTestProject`, and one that references a package that makes it one once it is restored, such as `Microsoft.NET.Test.Sdk`, `TUnit`, `xunit`, `MSTest` or `NUnit3TestAdapter`,
  since the props of those packages are not imported without a restore. A test project that sets `IsPackable` to `true` is taken to be not packed as well.
* **The assemblies are compiled in memory.** For a packed project that the release had, MSBuild of the SDK that the projects choose, as `dotnet --version` tells in their folder, runs a design-time build of the `Compile` target for each framework,
  the way an editor asks for the arguments of the compiler: in the `Release` configuration, without building the projects that it references, without running the compiler, and with `obj` and `bin` in a temporary folder,
  so nothing is written into the repository, not even an empty folder.
  The files that a project or its packages set as `CustomBeforeMicrosoftCommonTargets` and `CustomBeforeMicrosoftCSharpTargets` are imported as in a build. Only a project that replaces both in its own file, or the first one in its `.user` file, has its own `obj` and `bin` written to.
  MSBuild runs in a process of its own that comes with the tool, on the runtime of that SDK; when `sva` ends without stopping it, such as when it is killed, the process cancels its builds and ends.
  The compiler of `sva` then compiles the sources with those arguments, and runs the source generators and their options from `.editorconfig` files:
  a project of the repository that a project references, also as a source generator, is compiled from its sources as well, since it is not built yet. Only the metadata of the assemblies is made, as the build would make them with the `Release` configuration,
  and the types of the public API that come from a project of the repository are read from that metadata, also when the project is not packed or its package is new.
* **What is compared** is what [packages are compared by](#what-is-compared): frameworks (MA01, MI01), the public API, against the package of the release (as `--base release`, the default, does) or against the projects at the base (with `--base sources`, see below), dependencies (MI02, MA04, PA08), packed files and metadata (PA07), and added (MI21) and removed (MA51) packages.
  The packages of the release are found as [the release comes from](#where-the-release-comes-from), and a package that is not found fails the run (SVA1001).
  The changes of the sources tell what changed without changing the API, as for packages, with the preprocessor symbols of each framework.
  A change of a documentation comment is a patch change (PA07) when the project generates a documentation file, which is not there before the build.
* **The declared version is a floor.** A project whose `Version` (or `PackageVersion`) changed since the base and is a bump from the version of the release, such as `2.0.0` after `1.4.0`, raises the bump to that level,
  so that a major version that was raised by hand is what the release gets. Without a version in the name of the base, the version that the project declared at the base is compared instead.
  A version that did not change is not a floor: a project that declares none has the default of the SDK, `1.0.0`, on both sides, as one whose version the build sets, such as from a tag.
  The floor is the level of the version as it is written, which `--below-one` does not shift: `1.0.0` after `0.3.0` is a major bump.
* **Several projects can pack one package id**, such as a .NET tool with a project for each version of .NET, whose versions start with that of .NET, `10.6.2` and `8.6.2`: each is a line of versions of its own.
  A project is paired with the one at the base that has the same target frameworks, or else the same path, and the version that it declares is compared with the version of that one instead of that of the release, when the projects declared different versions at the base.
  A project without one, such as for a new version of .NET, declares no bump, unless none of the projects has one, as when they were joined to one project: then the highest version is compared with the release.
  A change of the sources or the project file of any of them is a change of the package. The API, the dependencies and the files are only compared for one of them, the one that declared the version of the release, or else the first one that the base has as well,
  which a warning (SVA1003) says for libraries. When none declared the version of the release and its package has other target frameworks than the compared project had, the API is not compared with the release, which a warning says as well.

The prediction fails (SVA1001) when it cannot be made, as the build would fail: a project that is not restored, or whose restore is out of date, because a package that it references has another version in its `obj/project.assets.json`;
MSBuild errors in the design-time build; an SDK that is not found or a build process of `sva` that does not start; packages of the release that are not found; and, with `--base sources`, projects at the base that cannot be restored.
What only the compile in memory of `sva` has, and the build would not, does not fail it: a source generator that cannot be loaded, such as one that was built for a newer compiler than that of `sva`, a source generator that throws,
and errors that only that compile reports. The public API of that package is then not compared, which its findings and a warning (SVA1003) say, and in the result it has `apiCompared` `false` and the reason in `apiNote`.
A source generator that was built for a newer compiler than the one that a build of the project runs, which is that of the SDK, or of a package such as `Microsoft.Net.Compilers.Toolset` when the build uses it, is not run: the compiler of the build does not run it either,
and warns about it (CS9057), which is an error when the project treats warnings as errors. A warning (SVA1003) names it, since the API that it would add is then missing in the prediction as in the build.
With `--base sources` the same applies to the projects at the base, which are compiled with the SDK of now: a warning says when only they have such a generator, since the release may have been built with a newer SDK.
A warning (SVA1003) also says when the compiler of the SDK is newer than that of `sva`, and when a `global.json` in a folder below that of `--projects` chooses another SDK than the one that all projects are built with.

The XAML of a WPF project is compiled by the design-time build, also with an SDK that only does so in Visual Studio, such as that of .NET 8, so targets of the project that hook into it run as well.
When the XAML uses types of other projects of the repository, these are compiled first and written to the temporary folder of `sva`, where the markup compiler reads them. XAML that cannot be compiled does not fail the prediction:
the public API of that package is not compared, and the warning has the errors of the markup compiler.

What a prediction does not see, and the packages of the build do:
* **What is packed from the output of the build**, such as the assemblies of analyzers, source generators and MSBuild tasks, or what targets add to the package during `dotnet pack`.
  A project that packs such files, such as with `IncludeBuildOutput` false and items packed from its output, has them without their content, because they are not there before the build, so their changes are not seen.
  The changes of its sources and of the files that it is built with are patch changes of its package instead, also when it packs nothing from its output, such as a package that only brings others, whose package from a build they do not change.
* **The documentation file**, which the build writes from the comments: a change of a comment is a patch change instead.
* **Targets that change the compiler arguments after `Compile` has its inputs**, such as by writing sources during the build, and analyzers that only the build runs. Source generators are run.
* **What depends on the output paths of a project**, such as a constant that is only defined when `OutDir` or `TargetPath` has a certain value: these are in the temporary folder of `sva` during a prediction.
* **A package whose API was not compared**, as above, has only its changed declarations, each a patch change that may change the API.
* **Projects in other languages than C#**, such as VB and F#, which are not compiled: the public API of their packages is not compared, and neither is that of a package whose project references one for its assembly,
  which a warning (SVA1003) says. A project that is only built first, such as with `ReferenceOutputAssembly` false, plays no part, and neither does one that compiles nothing.
* **The type helper of WPF**, `XamlGeneratedNamespace.GeneratedInternalTypeHelper`, which the build generates for XAML that uses internal types or members of its own project, and the design-time build for XAML that uses any of its types:
  whether the build has it is taken from the release. With `--base sources`, neither side has it.
* **What the XAML compiler of the Windows App SDK adds**, for WinUI projects with XAML: a public metadata provider, and public members of the classes that the XAML defines, which it generates from an assembly that it compiles first.
  The public API of a package whose release has them is not compared with the release, which a warning (SVA1003) says. With `--base sources`, neither side has them, and the API is compared.
  A class of another package that derives from such a class is compared with the release, and may be told as no longer implementing what is generated for its base class.
* **A base without a version in its name**, such as `--since origin/main`: there is no package to compare the API with, so a changed declaration is taken to leave it as it is, and a warning says so.
  The commit of a release, `--since commit:<sha>`, is given the version it was released as with `--base-version`, and `--base sources` compares the API with the projects at any base.

#### Comparing with the sources of the base
With `--base sources`, the public API is compared with that of the projects at the base, compiled in the same way, instead of with the packages of the release, so no package of the release needs to exist, be published or be found:

```powershell
dotnet restore Source/Shop.slnx
sva --projects Source/Shop.slnx --since commit:9d0e8b1f3c5a7e2d4b6f8a0c1e3d5f7a9b2c4d6e --base-version 1.4.0 --base sources --result prediction.json
```

```
The public API is compared with that of the projects at 9d0e8b1f3c5a7e2d4b6f8a0c1e3d5f7a9b2c4d6e (9d0e8b1), which are restored in a temporary copy and compiled as the projects are (--base sources), so no package of the release is read: what only the packages of a build have, such as assemblies and files that targets add when packing, is not compared.
The changes since 9d0e8b1f3c5a7e2d4b6f8a0c1e3d5f7a9b2c4d6e (9d0e8b1): 2 changed files.
Shop against its project at 9d0e8b1f3c5a7e2d4b6f8a0c1e3d5f7a9b2c4d6e (9d0e8b1) and its public API against the one compiled from it: major changes.
  MA18 major: The method 'Shop.Order.Cancel()' was removed. (Shop.dll, net10.0) at Source/Shop/Order.cs(31) before the change
Versioning: the changes are major and need a major bump, from 1 package compared with its project at the base.
major
```

* **The copy of the base is restored.** The projects at the base whose packages are compared are restored in the copy that they were evaluated in, together, with a solution of their own that is written into the copy in the folder of `--projects`,
  so that the restore reads the `NuGet.Config` files of the copy, and those above the repository, which are copied above the copy, as the restore of the projects reads those of the repository, and with the same SDK.
  A `NuGet.Config` above the temporary folder, which the restore reads as well, is told in a warning. The projects that they reference are restored with them.
  `NuGetAudit` is `false` for that restore, since a package that the base references may have a known vulnerability by now, which would fail it (NU1903). A restore that fails fails the run (SVA1001), with its errors.
* **The base is compiled as the projects are**: a design-time build of each framework of the projects at the base and of those that they reference, in the same build process of `sva`, then a compile in memory with their source generators, declarations only.
  The two sides are compiled by the same compiler with the same SDK, so a difference that only another compiler makes, such as one that the build of an old release used, is not a finding.
* **What only the packages of a build have** is compared with neither side: assemblies and files that targets add when packing, the documentation file, and dependencies beyond those that the evaluation gives. A line on the standard error says so once.
  The frameworks, the dependencies and the packed files that the evaluation gives are compared as without `--base sources`, and a package that is not packed anymore is still removed (MA51).
* `--base-version` names the version of the base, for `baseVersion` of the result and the floor of a declared version, and is not needed to compare: without it, the API is compared all the same.

#### One build in CI
The prediction gives the build its version, so that the build runs once and nothing after it can fail because of the bump. With Versioneer, the release that the changes are compared with comes from Versioneer, see [Where the release comes from](#where-the-release-comes-from), so no tag plays a part.
`vnr prepare` takes the lease of the package on a stable stage and finds the release base, `sva` compares with the sources of that commit, so no package of it needs to be found, and `vnr conclude` applies the bump to exactly that release and ends the lease,
also when the job fails or is cancelled, which then allocates nothing. On a prerelease stage, `vnr prepare` takes no lease and finds a base only on a hotfix branch, so elsewhere the version analysis is skipped, and `vnr conclude` versions the prerelease as `vnr next` does, which on a hotfix branch previews the hotfix, such as 1.3.11-u….
A GitHub Actions job, whose checkout has the whole history (`fetch-depth: 0`):

```yaml
    - name: Stage          # spt stage of Sundew.Packaging: the feeds and the configuration, without a version; outputs stage, stageFile and isStable
    - name: Restore        # dotnet restore Source/Shop.slnx, with the feeds of the stage
    - name: Prepare version
      id: prepare
      if: ${{ steps.stage.outputs.stage != 'none' }}
      run: >
        vnr prepare --stage-file "${{ steps.stage.outputs.stageFile }}"
        -o ">|lease={Lease}{NL}" ">|baseVersion={BaseVersion}{NL}" ">|baseCommit={BaseCommit}{NL}" ">|hotfix={Hotfix}{NL}"
        --output-file $GITHUB_OUTPUT
    - name: Version analysis
      id: version-analysis
      if: ${{ steps.prepare.outputs.baseCommit != '' }}
      run: |
        sva --projects Source/Shop.slnx --result prediction.json --since commit:${{ steps.prepare.outputs.baseCommit }} --base-version ${{ steps.prepare.outputs.baseVersion }} --base sources --max-bump "${{ steps.prepare.outputs.hotfix == 'true' && steps.stage.outputs.isStable == 'true' && 'patch' || '' }}"
        echo "bump=$(jq -r '.bump // "none"' prediction.json)" >> $GITHUB_OUTPUT
    - name: Version
      id: version
      if: ${{ always() && steps.stage.outputs.stage != 'none' }}
      run: >
        vnr conclude --stage-file "${{ steps.stage.outputs.stageFile }}" --lease "${{ steps.prepare.outputs.lease }}"
        --bump "${{ steps.version-analysis.outputs.bump }}"
        --job-status "${{ job.status }}"
        --force-version '"${{ secrets.SPP_FORCE_VERSION_IF_SET }}"'
        -o ">|version={Version}{NL}" ">|fullVersion={FullVersion}{NL}"
        --output-file $GITHUB_OUTPUT
    - name: Build          # dotnet build -c Release --no-restore -p:SppForceVersion=${{ steps.version.outputs.fullVersion }}, then test and pack once with that version
```

* **Before the first release** `vnr prepare` gives no base commit, so `sva` does not run, the bump is empty, and `vnr conclude` gives the first version of the line.
* **The bump** is that of the result file, `none` when `sva` compared no package. A failing `sva` fails the job, and `vnr conclude`, which runs anyway, then only ends the lease.
* **A hotfix** can only be a patch. A package that counts its patches in steps of 10 or 100 leaves room for hotfixes of older releases, such as 1.3.11 for 1.3.10 after 1.3.20 was released, and `vnr prepare` outputs `hotfix` `true` for a commit on a hotfix branch, one that the stage's pattern marks with a `(?<Hotfix>…)` group, that branched off such a release, which `vnr conclude` versions as the next patch of that release with the bump `none` or `patch`, or an empty bump, and refuses with a minor or major bump.
  So the version analysis of a hotfix runs with `--max-bump patch`, which fails the job with an error (SVA1002, exit code 2) that names what needs more than a patch, before anything is built; otherwise the maximum is blank, which allows any bump. A prerelease of a hotfix branch runs without the maximum, since a minor or major bump there previews the new line.
  Alternatively, the version analysis can be skipped for a hotfix, with `&& steps.prepare.outputs.hotfix != 'true'` in its condition: the bump is then empty, which is all a hotfix needs, and a change that needs more than a patch is not noticed.
* **`--base sources`** needs no package of the release: a release whose packages were never published, or not yet, is compared all the same, and the API is compared with that of the very commit whose version is bumped.
  `--base release` compares with the packages of `baseVersion` instead, which must then be found, see [Where the release comes from](#where-the-release-comes-from).
* **A package whose public API was not compared** has the bump of its changed declarations, each a patch change, which can be too low. `sva` exits with 0 then, since the build may well succeed: only `apiCompared` `false` in the result file, and a warning (SVA1003), tell.
  A pipeline that would rather stop before the build can check the result file in the version analysis step:
  `jq -e '[.packages[] | select(.base == "project" and (.apiCompared | not) and ((.changedDeclarations // []) | length > 0))] | length == 0' prediction.json`.
  It can also compare the packages of the build afterwards with `sva --packages artifacts --projects Source/Shop.slnx`, in the same way, when what a prediction does not see matters.

The Sundew.Packaging README has the whole workflow, with the release notes and the GitHub release that tags the commit that was built.
A repository without Versioneer compares with the release tag, the default of `--since`, and takes its version from `spt version`, which applies the bump to the version of the tag:

```powershell
$bump = (sva --projects Source/Shop.slnx --result prediction.json) ?? 'none'
$prediction = Get-Content prediction.json | ConvertFrom-Json
$version = spt version --project-file Source/Shop/Shop.csproj --stage-file artifacts/stage.json --bump "$bump" --base "$($prediction.baseVersion)" -o "{FullVersion}"
```

Then tag the version that was built, since the tag is the next release base.

### The result file

```json
{
  "level": "major",
  "bump": "major",
  "maxBump": null,
  "bumpAllowed": true,
  "versionsBelowOne": "shifted",
  "base": { "name": "v.1.4.0", "commit": "9d0e8b1c2a" },
  "packages": [
    {
      "id": "Shop",
      "version": "2.0.0",
      "base": "package",
      "baseVersion": "1.4.0",
      "commit": "4f1c2e9a7b",
      "baseCommit": "9d0e8b1c2a",
      "level": "major",
      "bump": "major",
      "otherContracts": [],
      "findings": [
        {
          "rule": "MA18", "level": "major", "subject": "M:Shop.Order.Cancel", "message": "The method 'Shop.Order.Cancel()' was removed.", "assembly": "Shop.dll", "frameworks": [ "net10.0", "netstandard2.0" ],
          "location": { "path": "Source/Shop/Order.cs", "line": 31, "isBeforeChange": true }
        }
      ],
      "notes": []
    }
  ],
  "packagesWithoutBaseline": [],
  "baselinePackagesNotFound": [],
  "unshippedFiles": [ "Source/Shop.Tests/OrderFixture.cs" ],
  "unanalyzedFiles": [],
  "notes": []
}
```

* `base`: the base of the changes of the sources, such as the tag of the release, when they were compared. For a package, `package` when it was compared with a package, and `sources` when it was compared with its sources at the base, whose `baseVersion` is `null` when the name of the base has no version.
* `level` and `bump`: the level of the changes, and the bump of the version that they need, for all packages and for each of them.
* `maxBump` and `bumpAllowed`: the maximum of `--max-bump`, or `null` without one, and whether the bump is at most that, which it is without a maximum and without a bump. When it is `false`, the exit code is 2.
* `subject`: the documentation comment id of a symbol, the name of a declaration, or the framework, assembly, dependency, file or metadata element that a finding is about.
* `location`: the file and the line of a finding, relative to the root of the repository; `isBeforeChange` when the line is one of the file before the change, as for what was removed. The line is 0 for a file as a whole.
* `notes`: what could not be compared, such as an assembly that could not be read or a project file that changed; at the end, what the comparison of the sources could not look at for the repository as a whole, such as a build file that several projects share.
* `packagesWithoutBaseline` and `baselinePackagesNotFound`: the packages that could not be paired. A package without a baseline that is known to be added has the `rule` MI21 and its `level`.
* `unshippedFiles` and `unanalyzedFiles`: the changed files that no package ships, and the changed paths of what shipped assemblies are built from whose effect is not analyzed (PA11).
* With `--projects`: `prediction`, `true` when the bump was predicted from the projects without packages; `baseVersion`, the version in the name of the base, or `null`; `declaredLevel`, the level that the versions of the projects declare in a prediction, or `null`;
  and `removedPackages`, each with its `id`, `version`, `rule` MA51, `level` and `reason`.
  A package that was made from its project has the `base` `project`; `apiCompared`, `true` when its public API was compiled from its projects and compared with the package of the release, which `apiBase` `package` names, or with its project at the base compiled as well, which `apiBase` `sources` names (`--base sources`), or when it has no assemblies that code compiles against, such as a .NET tool or a package that only brings others, and `false` otherwise,
  with the reason in `apiNote` and the `changedDeclarations` that may change the public API; and `sdk`, the `version` of the SDK whose MSBuild gave the arguments of the compiler, its `msbuild` and its `compiler`.

## The level of a change
`Sundew.ChangeAnalysis.Versioning` tells what a change means for the version of a package: is it a major, a minor or a patch change?
`ApiComparer` compares the public API of two versions of an assembly, the one that consumers have and the one that is to be released, and gives each difference its rule:

```csharp
var comparison = ApiComparer.Compare(baseAssembly, assembly);
Console.WriteLine(comparison.Level);
foreach (var finding in comparison.Findings)
{
    Console.WriteLine($"{finding.Rule.Id} {finding.Level} {finding.SymbolId}: {finding.Message}");
}
```

```
Major
MA18 Major M:Shop.Order.Cancel: The method 'Shop.Order.Cancel()' was removed.
MI09 Minor M:Shop.Order.Ship: The method 'Shop.Order.Ship()' was added.
```

The level of a rule follows from what a change can do to a consumer of the base, and the level of a comparison is the highest level of its findings:

| Level | A change is of that level when | Such as |
| --- | --- | --- |
| Major | A consumer can break: it fails at run time without being compiled again, it no longer compiles, it compiles with a warning in code that was clean, or it means something else. | A member is removed, a parameter is added or renamed, a class is sealed, a parameter stops accepting null. |
| Minor | No consumer breaks, but the contract is larger or more permissive: code written against the new version may not work with the old one. | A type or member is added, a class is unsealed, a parameter starts to accept null, `[Obsolete]` is added. |
| Patch | What ships differs and its contract does not. | An override is added while the member it overrides stays, `[DebuggerDisplay]` changes. |

`VersioningRules` lists the rules. The id of a rule tells its level: MA, MI or PA, and a number.

Both versions are Roslyn symbols, so each of them can be an assembly that was built or the assembly of a compilation of sources, `Compilation.Assembly`.
An assembly that was built is read through a compilation that references it:

```csharp
static IAssemblySymbol Load(string assemblyPath, IEnumerable<MetadataReference> references)
{
    var reference = MetadataReference.CreateFromFile(assemblyPath);
    var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, metadataImportOptions: MetadataImportOptions.All);
    var compilation = CSharpCompilation.Create("Api", references: references.Append(reference), options: options);
    return (IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(reference)!;
}
```

The references are the assemblies that the assembly uses: a type of an assembly that is not among them is compared by its name.
With all members imported, a member that became internal is told from one that was removed. Without, it counts as removed, which is the same level.

What is compared:
* **The public API** is what code outside of the assembly can use: public types and their public and protected members.
  A protected member only counts when its type can be derived from outside of the assembly. What is internal never counts, also not for the assemblies it is visible to.
* **Types and members are matched by their documentation comment ids** and compared part by part:
  accessibility, modifiers, base types and interfaces, signatures, constraints, nullability, constant values and attributes.
  A member whose parameters changed has another id. When a type lost a single member of a name and gained a single one, they are taken to be the same member.
* **What consumers override or implement** counts for more: a change that is harmless for the code that calls a member can break the type that overrides it,
  such as a constraint that is removed from a virtual generic method or a parameter of an interface member that starts to accept null.
* **Experimental API.** A difference in API that the base marks with `[Experimental]` is at most a minor change, because its consumers have accepted that it changes.
* **Exhaustive cases.** A case that is added to a `union` or to a `closed` hierarchy is a major change, because consumers handle all cases.
  The same goes for the types and enums that an attribute marks as exhaustive, by default `[DiscriminatedUnion]` of Sundew.DiscriminatedUnions (`ApiComparisonOptions.ExhaustiveAttributes`).
* **The members of an extension block** are part of the API as the static methods that implement them, which is also what an extension method is.

What the comparison does not see is what leaves the public API as it is: the bodies of members, what is not public, and what the code does.
So the level is a minimum, and `ChangeLevel.None` says that the public API does not differ, not that nothing changed.
The sources and the assembly that is built from them give the same findings: the tests compare every case both ways and require that.
As a second opinion they run `Microsoft.DotNet.ApiCompat.Tool`, the tool of the .NET SDK that reports breaking changes, on the same cases. What it reports is a major change here, except where it is known why not.

### Comparing packages
`PackageReader` reads packages and `PackageComparer` compares two versions of one, which is what `sva` does for each package, see [What is compared](#what-is-compared):

```csharp
if (PackageReader.ReadPackage("artifacts/Shop.2.0.0.nupkg").TryGet(out var package, out var error) &&
    PackageReader.ReadPackage("baseline/Shop.1.4.0.nupkg").TryGet(out var basePackage, out error))
{
    var options = new PackageComparisonOptions { DependencySources = [new GlobalPackagesFolder(GlobalPackagesFolder.GetDefaultPath())] };
    var comparison = PackageComparer.Compare(basePackage, package, options);
    Console.WriteLine($"{comparison.Level}, declared {comparison.DeclaredLevel}, needs {comparison.GetRequiredLevel()}");
    foreach (var finding in comparison.Findings)
    {
        Console.WriteLine($"{finding.Rule.Id} {finding.Subject} {string.Join(", ", finding.Frameworks)}: {finding.Message}");
    }
}
else
{
    Console.WriteLine(error.Message);
}
```

`PackageReader.Read` reads every package of a folder. An `IPackageSource` finds the dependencies of a package: `PackageSet` among packages that were read, and `GlobalPackagesFolder` in the global packages folder.
`VersionLevels` gives the level that a version declares against another, and the level that a version below 1.0 needs.

### Comparing the changes of sources
`SourceComparer` relates the changes of a repository to the packages that were built from it, as [The changes of the sources](#the-changes-of-the-sources) describes, and adds them to the comparison of a package:

```csharp
var changes = await new GitChangeSource(repositoryPath, new GitWorkingTreeSinceTag("v.*")).GetChangesAsync();
if (changes.TryGet(out var changeSet, out var changeError) && PackageReader.Read("artifacts").TryGet(out var packages, out var packageError))
{
    var sourceComparison = SourceComparer.Compare(changeSet, packages, new SourceComparisonOptions(repositoryPath));
    foreach (var packageChanges in sourceComparison.Packages)
    {
        foreach (var change in packageChanges.Changes)
        {
            Console.WriteLine($"{change.Rule.Id} {change.Location}: {change.Message}");
        }
    }

    // SourceComparer.Combine(comparison, sourceComparison.GetPackage(comparison.Package.Id)!) gives the findings of a comparison of packages their lines.
}
```

A package has the debug information of the assemblies it runs with in `Package.DebugInformation`, read from a symbol package beside it, from its `.pdb` files or from the assemblies themselves.

## How it works

### 1. Reading the assemblies of a build
The assembly of a project says what refers to what: the code of each member names the members and types it uses.
`AssemblyCodeBaseLoader` reads that for each project and makes an index of it, which is what the analysis runs on:
* The types and members that the project declares.
* The dependencies of each of them, see step 3.
* The entry points of the project, see step 4.
* The source files that the assembly was compiled from, and the language version and the preprocessor symbols they were parsed with, which its debug information has.

What the compiler made of the code is given back to the member that declares it: the methods and types of lambdas, local functions, iterators and asynchronous methods are code of that member,
the initializer of a field is code of the field, and what a record declares for its members is the record.
The names the compiler gives those are not part of the language. The tests therefore run every scenario on the compilations as well, where the compiler itself says what refers to what, and require the assemblies to give the same.

### 2. From changes to affected symbols
The analysis does not look at changed lines. It compares the declarations of the two versions of a file: a declaration is changed when its tokens are.
* A change of whitespace, comments or formatting affects nothing, and neither does moving a declaration within its file or renaming the file.
  Line endings do not count either, also not those inside a string that spans lines: git may keep a file with other line endings than the ones it is checked out with.
* A change inside a member affects the member. A change of what a type declares outside of its members, such as its base types, attributes or primary constructor, affects the type.
* A member that was removed affects its type and the members of that name that are left in the type and its base types, because code that used the member now uses one of them if it still compiles.
  Only the type itself can use a private member, so the removal of one affects just the remaining overloads.
* A member of an enum that is declared without a value counts on from the last member before it that has one, and from zero when there is none.
  So it gets another value without a change of its own, and is affected, when a member is added or removed before it, when the members are put in another order
  and when the value it counts on from is written differently.
* A file is compared the way each project compiles it, so code that a directive disables for a project does not count for that project.
* A change of a project file affects the project as a whole.

An assembly does not say which declaration of a file declares which of its symbols, so the symbol of a changed declaration is found by its names:
a type by its name and the types and the namespace around it, a member by its name in its type, and an overload by its parameters.
Where the names do not tell overloads apart, all of them are affected, which impacts more and misses nothing.

### 3. From affected symbols to impacted symbols
A symbol is impacted when it depends on an impacted symbol:
* **References.** A member or type references what its code and its declaration use, including what the compiler calls on its behalf:
  conversion and other operators, the methods behind `foreach`, `await`, `using`, deconstruction and patterns, collection initializers and query expressions.
* **Abstractions.** Code that uses an interface member or a member that can be overridden may run any implementation of it.
  So when an implementation is impacted, the member it implements or overrides is impacted too, and with it everything that uses the abstraction.
* **Constants.** The compiler replaces a constant by its value wherever it is used, so no assembly refers to it. When a constant changes, what uses it is looked up in the sources:
  a declaration uses a constant when it writes its name qualified with its type, with a type that derives from that one or with an alias of them,
  or on its own where the constant is known by its name: in its type, in the types that derive from it and where a `using static` directive imports it.
  A constant that is computed from a changed constant has changed as well, and so on. That includes a member of an enum that counts on from another member.
  The members of an enum are part of the enum: what uses the enum depends on each of them.
* **Members that run without being called.** A constructor, a finalizer or an instance initializer runs for whatever uses the type, so the type depends on them.
  The same goes for the implementation of a member that is declared outside of the code base, such as `Dispose`, `ToString` or `Equals`: the framework may call it for whatever has an instance.
  A module initializer runs when its assembly is loaded, so the project depends on it.
* **Members that the compiler declares.** A default constructor or the members of a record have no declaration that could change, only that of their type. What depends on such a member depends on its type.
* **Projects.** A project that is impacted as a whole impacts the projects that reference it.

### 4. From impacted symbols to entry points
An entry point is impacted when its symbol is, or when something its provider says it depends on is. For a TUnit test that is:
* The test class, which TUnit creates for each test: its constructors, initializers and base classes, and `Dispose` and the like.
* The hooks that run before and after the test: `[Before]` and `[After]` of the test class and its base classes, those of the assembly, and `[BeforeEvery]` and `[AfterEvery]`, also of referenced projects.
* The data sources that are named by a string, such as `[MethodDataSource("Orders")]`, and the properties TUnit injects.

A test that a class inherits through `[InheritsTests]` is a test of that class, also when the base class is in another project. A test method with several sets of arguments is one test.

A `[DynamicTestBuilder]` method is no test. Each `DynamicTest<T>` it creates, also in its lambdas and local functions, is a test of the method that the expression of its `TestMethod` calls on `T`, such as `Places` for `x => x.Places(1)`.
Its filter is the tree node path of that method in `T`, with the assembly of `T` when that is a referenced project. The tests depend on the builder and its class too.
As the builder references the methods of all its tests, a change of what one of them reaches impacts every test of the builder.
When a test of a builder may not be found that way, the builder also stands for every test of the test project: when the expression is not a call on `T` written in place, when `T` is a type parameter,
or when the builder uses code that is not of .NET or TUnit outside the expressions, such as a method it gives its context, a factory of tests or a field, as that code can create tests too.
Its line is then `/*/*/*/*`, which is written alone, as it selects the tests of the other lines too.

## What is not analyzed
The analysis is conservative where it can be, and reports what it cannot relate to the code:
* **Files that are not C# sources of a project of the analysis**, such as `Directory.Build.props`, `Directory.Packages.props`, resources and data files, are returned as unanalyzed changes.
  Whether they impact an entry point is not known, so it is up to the caller to decide, for example to run all tests.
  The analysis of a test project only knows the projects the test project references, so the sources of other projects are unanalyzed changes to it as well.
* **Reflection, dependency injection by convention and `dynamic`** leave no reference in the code. A type that is only created by a container is reached through whatever registers it by naming it.
* **Abstractions are followed to every implementation.** A test that uses an interface is impacted by a change of any implementation of it that the test project references, also one the test does not use. The same goes for the type arguments of a generic interface.
* **A call of a member that can be overridden is a call of the member that declares it first.** An assembly does not say which type a member is called on.
  So a test that calls an override is also impacted by a change of the member it overrides, and through that member by a change of its other overrides.
* **The uses of a constant are found by its name.** A declaration that writes the name of a changed constant the way that constant can be written is taken to use it, also when it means something else of that name. That impacts more, and misses nothing.
* **Naming a member is not using it.** `nameof(Method)` is a text in an assembly. Only another name changes it, and that changes what names the member as well.
* **An enum is also used without naming a member:** by a number that is converted to it, by all of its values or by their names. So the members of an enum are part of it:
  whatever uses the enum is impacted when a member is added, removed or given another value, also where that makes no difference to it.
  A code base that is analyzed from Roslyn compilations instead of assemblies is the exception: there such a use is only impacted when a member is removed.
* **What was not built is not there.** The assemblies have to be those of the files as they are: the analysis is of the build that it runs after.
* Only C# projects are analyzed.

## Requirements
* `sia` needs the .NET 10 runtime or a later one, and the git command line.
* `sva` needs the .NET 10 runtime or a later one, and the git command line unless only packages are compared. A prediction needs a .NET 8 SDK or a later one for the projects, and runs its MSBuild on the runtime of that SDK.
* The libraries need .NET 10 or later.
* `Sundew.ChangeAnalysis.Git` needs the git command line.

## Extending
Another source control system implements `IChangeSource` and returns a `ChangeSet` of `FileChange`s, a union of `AddedFile`, `ModifiedFile`, `DeletedFile` and `RenamedFile`.
It can say what the changes are relative to with the `Bases` of the `ChangeSet`.
Another kind of entry point, such as the tests of another test framework or the endpoints of a web application, implements `IAssemblyEntryPointProvider`, which finds the entry points in an assembly:

```csharp
public sealed class ConsoleCommandAssemblyProvider : IAssemblyEntryPointProvider
{
    public string Kind => "ConsoleCommand";

    public IEnumerable<AssemblyEntryPoint> GetEntryPoints(AssemblyDefinition assembly, IReadOnlyList<AssemblyDefinition> referencedProjects)
    {
        // The types that the sources of the assembly declare, nested types included.
        foreach (var method in AssemblyIndexer.GetDeclaredTypes(assembly).SelectMany(x => x.Methods))
        {
            var command = method.CustomAttributes.FirstOrDefault(x => x.AttributeType.Name == "CommandAttribute");
            if (command is { ConstructorArguments: [{ Value: string verb }] })
            {
                // The dependencies are what runs for the entry point without being referenced by it, here the type that declares the command.
                yield return new AssemblyEntryPoint(method.Name, [verb], method, [method.DeclaringType]);
            }
        }
    }
}
```

The provider is given to `AssemblyCodeBaseLoader`, and the analysis reports its entry points as `GenericEntryPoint`s: what the index says about them, their name, their kind and their values.
To get them as entry points of a type of their own, the analysis is given an `IEntryPointProvider` of the same kind, which creates them from the index. It also finds them in a compilation, for a code base of Roslyn compilations:

```csharp
public sealed record ConsoleCommand(SymbolId Symbol, string Name, string Verb) : EntryPoint(Symbol, Name);

public sealed class ConsoleCommandProvider : IEntryPointProvider
{
    public string Kind => "ConsoleCommand";

    public IEnumerable<EntryPointDeclaration> GetEntryPoints(CodeProject project, CancellationToken cancellationToken)
    {
        foreach (var (method, verb) in FindCommandMethods(project.Compilation))
        {
            if (SymbolId.TryCreate(method, out var symbolId))
            {
                yield return new EntryPointDeclaration(new ConsoleCommand(symbolId, method.Name, verb), method, [method.ContainingType]);
            }
        }
    }

    public ImmutableArray<string> GetValues(EntryPoint entryPoint)
    {
        return [((ConsoleCommand)entryPoint).Verb];
    }

    public EntryPoint? Create(SymbolId symbol, string name, ImmutableArray<string> values)
    {
        return values is [var verb] ? new ConsoleCommand(symbol, name, verb) : null;
    }
}
```

For `sia`, the two providers are paired in a [plugin](#plugins), which also says how an entry point is run:

```csharp
[assembly: EntryPointPlugin("commands", typeof(ConsoleCommandPlugin), "Commands.Abstractions")]

public sealed class ConsoleCommandPlugin : IEntryPointPlugin
{
    public IAssemblyEntryPointProvider AssemblyEntryPointProvider { get; } = new ConsoleCommandAssemblyProvider();

    public IEntryPointProvider EntryPointProvider { get; } = new ConsoleCommandProvider();

    public string GetFilter(EntryPoint entryPoint) => ((ConsoleCommand)entryPoint).Verb;

    public ImmutableArray<string> GetFilters(IReadOnlyList<EntryPoint> entryPoints) => [.. entryPoints.Select(this.GetFilter)];
}
```

A program of your own can also use the providers directly, as in [Using the analysis from code](#using-the-analysis-from-code).
A code base does not have to be built either: a `CodeBase` is a set of `CodeProject`s, each with a Roslyn `Compilation`, which the analysis indexes as far as the changes reach (`ProjectIndexer` creates the index of one).
That compiles the code a second time when it is built anyway, so it is for when it is not.
