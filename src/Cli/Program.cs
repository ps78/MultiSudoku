using SudokuLib.Api.Services;
using SudokuLib.Data;

namespace SudokuLib.Cli;

/// <summary>
/// Command-line front end. It goes through the same <see cref="PuzzleService"/> the HTTP host uses,
/// so the two cannot drift apart, but it calls it in-process — no server needs to be running, and
/// batch work such as benchmarking a corpus is not paying for HTTP.
/// </summary>
public class Program
{
    public static async Task<int> Main(string[] rawArgs)
    {
        var args = new Args(rawArgs);

        var catalog = new GeometryCatalog();
        var puzzles = new PuzzleService(catalog, new SolverPool(catalog));
        var solvers = new SolverPool(catalog);

        // Everything that needs the store is built on first use: opening a database for
        // 'multisudoku strategies' would create a file nobody asked for. The context is disposed at
        // the end only if something actually asked for one.
        var context = new Lazy<PuzzleDbContext>(() =>
        {
            var opened = DatabaseCommands.Open(args, out _);

            // A shape composed in the builder exists only as a row, so the catalogue cannot know
            // about it until the store is open. Without this the cli could list a puzzle of one and
            // then refuse to draw, solve or rate it.
            catalog.RegisterKnown(opened.Geometries.ToList());

            return opened;
        });
        var library = new Lazy<PuzzleLibrary>(() => new PuzzleLibrary(context.Value, catalog));
        var writer = new Lazy<PuzzleWriter>(() => new PuzzleWriter(context.Value));
        var miner = new Lazy<ExampleMiner>(() => new ExampleMiner(puzzles, library.Value, solvers));
        var selector = new Lazy<ExampleSelector>(() => new ExampleSelector(miner.Value));

        var commands = new Commands(catalog, puzzles, library, writer, miner, selector);
        var database = new DatabaseCommands();
        var accounts = new AccountCommands();
        var mail = new MailCommands();

        try
        {
            switch (args.Command.ToLowerInvariant())
            {
                case "geometries": commands.Geometries(); break;
                case "strategies": commands.Strategies(); break;
                case "library": await commands.Library(args); break;
                case "show": await commands.Show(args); break;
                case "solve": await commands.Solve(args); break;
                case "analyze": await commands.Analyze(args); break;
                case "generate": await commands.Generate(args); break;
                case "generate-cross": await commands.GenerateCross(args); break;
                case "export": await commands.Export(args); break;
                case "benchmark": commands.Benchmark(args); break;
                case "engine-bench": new EngineCommands().Bench(args); break;
                case "strategy-bench": new StrategyCommands().Bench(args); break;
                case "explain": await commands.Explain(args); break;
                case "mine-examples": commands.MineExamples(args); break;

                // the puzzle store; see docs/persistence-plan.md
                case "import": await database.Import(args); break;
                case "rate": await database.Rate(args); break;
                case "backfill-techniques": await database.BackfillTechniques(args); break;
                case "db": await database.Status(args); break;
                case "verify": await database.Verify(args); break;

                // who may sign in, and who may administer. Here as well as in the API because the
                // API cannot be the answer: administering needs an administrator, and the first one
                // has to come from somewhere that is not the admin surface. See AccountCommands.
                case "accounts": await accounts.Run(args); break;

                // asks the provider whether it will take a message, and says what it answered
                case "mail-test": await mail.Test(args); break;

                case "":
                case "help":
                case "--help":
                    PrintUsage();
                    break;

                default:
                    Console.Error.WriteLine($"Unknown command '{args.Command}'.\n");
                    PrintUsage();
                    return 2;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException
                                      or IOException or InvalidOperationException)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
        finally
        {
            if (context.IsValueCreated)
                context.Value.Dispose();
        }

        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            multisudoku - build, solve and inspect (multi-)Sudokus

            USAGE
              multisudoku <command> [arguments] [options]

            COMMANDS
              geometries                       list the geometries the core can build
              strategies                       list the solving techniques, easiest first
              library [<collection>]           list the collections, or the puzzles of one
              show <puzzle-id>                 print a stored puzzle
              solve                            solve by brute force, reporting the solution count
              analyze                          solve the way a person would and report the path
              generate                         generate single-grid puzzles at a target difficulty
              generate-cross                   generate 5-cross puzzles
              export <puzzle-id>               write a puzzle and its solution to an .xlsx file
              benchmark                        time the brute-force solver over a corpus
              engine-bench                     time the engine the browser runs (src/Engine) on the
                                               18 crosses and 20 hard 9x9s, one call at a time like
                                               the browser's page. --data <file> reads the set from a
                                               file, --export <file> writes it, --tasks solve,hint,human,
                                               --json <file> writes the timings for the page to show
              strategy-bench                   time a full human solve technique by technique, on
                                               200 bundled 9x9s and the 18 crosses. --data <file>
                                               reads an engine-bench set instead, --only/--skip <text>
                                               filter it by name, --trace <file> writes a hash of
                                               each solve path for comparing two runs
              explain                         solve step by step, showing each technique's premise
              mine-examples                    find worked examples for the technique pages

            DATABASE COMMANDS (the puzzle store; see docs/persistence-plan.md)
              import                           read the bundled corpora into the database
              rate                             measure puzzles the current catalogue has not rated
              backfill-techniques              index which techniques each rated solve used
              db                               what the database holds
              verify                           count every stored puzzle's solutions and name the ones
                                               without exactly one. Skips a collection over 100 000
                                               puzzles unless named with --collection <id>

            ACCOUNTS (the user store; see docs/auth-plan.md)
              accounts                         who may sign in, and who may administer
              accounts add <name>              add somebody: --email <address> lets them sign in,
                                               --admin lets them use the endpoints that write the
                                               corpus. This is how a published installation gets its
                                               first administrator: the API cannot make one, because
                                               making one needs one
              accounts set <id>                --email, --name, --admin/--no-admin, --enable/--disable
              accounts code <id-or-email>      make a one-time code and print it, sending nothing.
                                               The way in when the mail provider is not working, and
                                               the reason a provider outage is not a locked door
              mail-test <address>              ask the provider whether it will take a message, and
                                               report what it said. Run it where the configuration
                                               is: ./pi.sh cli mail-test you@example.com

            PUZZLE OPTIONS (for solve / analyze / show / export / explain)
              --geometry <id>                  geometry id, default standard-9x9
              --values <string>                one character per cell, '0' for empty
              --puzzle <id>                    a stored puzzle's id instead. A puzzle is named by its
                                               own id now, not by a collection and an index

            OTHER OPTIONS
              --level <level>                  hardest technique to use: Beginner..Expert
              --no-backtracking                forbid guessing in analyze / generate
              --count <n>                      how many puzzles to generate
              --minimal                        generate the old way — make minimal puzzles and keep
                                               the ones that happen to match. Always used for
                                               Expert; below it the puzzle is dug to the level
                                               instead, which is the only way to reach an easy one
                                               on a cross
              --givens <n>                     stop digging at this many clues
              --block <rows>x<cols>            block shape for generate, default 3x3
              --no-save                        generate without storing; both generators store by
                                               default, into the 'generated' collection
              --collection <id>                store generated puzzles here instead
              --limit <n>                      how many puzzles to read for library / benchmark
              --set <name>                     corpus for benchmark: opensudoku, magictour, playersforum
              --subset <name>                  subset of that corpus, e.g. very_hard
              --parallel <n>                   cores for benchmark and for rate, default all of them
              --marks                          also print pencil marks
              --path                           print every step, not just the summary
              --technique <slug>               explain: only show this technique's steps

            DATABASE OPTIONS
              --db <path>                      corpus file, default $MULTISUDOKU_DB or data/ in the repo
              --user-db <path>                 players and their results, default $MULTISUDOKU_USER_DB
                                               or data/ in the repo. Read by 'db'; never written here
              --source <id>                    import one corpus: cross5, opensudoku, magictour,
                                               playersforum. Default is all but playersforum, which
                                               is 3.1M puzzles and asks to be named
              --limit <n>                      puzzles per corpus for import; puzzles to rate for
                                               rate, default 100
              --rate                           rate straight after importing
              --parallel <n>                   cores to rate on, default all of them
              --verbose                        report progress as it goes

            LIBRARY OPTIONS
              --collection <id>                only this collection
              --type <id>                      only this puzzle type, e.g. classic-9x9
              --difficulty <level>             only this rating: beginner..expert, or machine
              --min-total-score <n>            only puzzles whose measured solve cost at least this,
                                               every deduction added up. Grows with the grid, so it
                                               does not compare across sizes
              --max-total-score <n>            ... and at most this. Either end may be left out
              --sort <key>                     order by id, givens, totalScore, maxScore,
                                               deductions or cellsLeft. The last one is what orders
                                               the puzzles no solve got through; the costs cannot
              --desc                           order the other way. Unknowns stay last regardless
              --limit <n>                      page size, default 50
              --page <n>                       which page, default 1

            MINE-EXAMPLES OPTIONS
              --collection <id>|all            collection to walk, default the single-grid ones
              --limit <n>                      puzzles per collection, default all
              --per-technique <n>              examples to keep, default 2 (harder ones get more)
              --budget-seconds <n>             wall clock per puzzle, default 60
              --branch <n>                     also follow n levels of non-cheapest technique, for
                                               the techniques a cheaper one always beats
              --practice <n>                   practice boards to keep on top, default 20
              --branch-limit <n>               puzzles the branched pass walks, default 100
              --max-verified <n>               candidates verified per technique, default 6 per wanted
              --dry-run                        report what was found without writing anything
              --out <path>                     where to write, default Resources/techniques/examples.json;
                                               the practice boards go in practice/ beside it
              --verbose                        name each puzzle and technique as it is processed

            EXAMPLES
              multisudoku library
              multisudoku library cross5
              multisudoku library --difficulty machine --sort cellsLeft
              multisudoku library opensudoku-hard --min-total-score 500 --max-total-score 900
              multisudoku library magictour-top1465 --sort totalScore --desc
              multisudoku show 233364873aa8cac5
              multisudoku analyze --puzzle 233364873aa8cac5 --path
              multisudoku solve --values 0400000000000000002000570090095482010207169030003920500069841274926718357182356940
              multisudoku generate --count 3 --level Intermediate --no-backtracking
              multisudoku generate --count 3 --level Beginner --no-save
              multisudoku generate-cross --count 2
              multisudoku generate-cross --geometry cross5-9x9 --count 2 --level Beginner
              multisudoku library generated
              multisudoku explain --puzzle 233364873aa8cac5
              multisudoku mine-examples --collection opensudoku-easy --limit 20 --dry-run
              multisudoku import --source cross5
              multisudoku rate --limit 20
              multisudoku rate --collection playersforum-hardest --parallel 4
            """);
    }
}
