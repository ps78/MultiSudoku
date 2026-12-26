namespace SudokuLib.Strategies.Explain;

/// <summary>
/// The prose half of the strategy catalogue: how each technique is explained and where else it is
/// written up. What it is called is the strategy's own <see cref="ISolverStrategy.Name"/>.
///
/// It lives here rather than on the strategies themselves for two reasons. A strategy is
/// discovered by reflection and must keep a parameterless constructor, so this cannot ride along
/// as a constructor argument without putting a paragraph of copy in every class header. And the
/// copy wants to be read as a whole — thirty-nine explanations that share a vocabulary are worth
/// proof-reading side by side, which they cannot be while they are scattered over thirty-nine
/// files.
///
/// The mapping is by <see cref="Type"/>, so adding a technique without adding an entry here is
/// caught by <c>TestTechniqueCatalogue</c> rather than by a blank page.
/// </summary>
public static class TechniqueCatalogue
{
    #region Fields

    private static readonly Dictionary<Type, TechniqueInfo> _byType = new()
    {
        [typeof(FullHouseStrategy)] = new(
            "full-house",
            "A house with one empty cell left takes the one symbol missing from it.",
            """
            A row, column or block holds each symbol exactly once. So when every cell of one but a
            single empty cell is filled, that cell can only be the symbol the house does not yet
            have — there is nothing to choose between.

            It is the cheapest deduction in the game and worth looking for first: every value
            placed by any other technique tends to leave a house one short somewhere else, which
            is why a solve spends most of its steps here.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Full%20House"),

        [typeof(CrossHatchingStrategy)] = new(
            "cross-hatching",
            "A symbol blocked out of every cell of a block but one goes in that one.",
            """
            Pick a symbol and a block. Every row and column already holding that symbol blocks the
            cells of the block it crosses, and cells already filled block themselves. When exactly
            one cell survives, the symbol goes there.

            It is the hidden single a player finds without writing anything down: the blocking
            lines run visibly through the block, so the whole argument is one look. The same
            deduction along a row is a hidden single too, but its blockers are scattered over nine
            columns and three blocks and it has to be checked cell by cell — which is why the two
            are separate techniques here and this is the cheaper one.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Hidden%20Single"),

        [typeof(NakedSingleStrategy)] = new(
            "naked-single",
            "A cell with one candidate left takes it.",
            """
            Cross off, for one cell, every symbol already present in its row, its column and its
            block. If exactly one survives, that is the cell's value.

            The mirror image of the hidden single: this one argues from the cell ("nothing else
            fits here"), the hidden single argues from the house ("this fits nowhere else"). Both
            are forced, and which of them you notice first is a matter of how you are looking.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Naked%20Single"),

        [typeof(HiddenSingleStrategy)] = new(
            "hidden-single",
            "A symbol with only one place left in a house goes there.",
            """
            Every symbol appears exactly once in each house. So if within one row, column or block
            a symbol is a candidate in only one cell, it must go in that cell — even when that cell
            has plenty of other candidates and looks undecided.

            That is where the name comes from: the deduction is hidden behind the cell's other
            candidates. Scanning a house symbol by symbol finds these; scanning cell by cell does
            not.

            In practice this is the scan along a row or column, because the same deduction inside a
            block is cross-hatching and is looked for first. It is the dearer of the two: a block's
            blocking lines can be taken in at a glance, where a line's come from nine different
            columns and three different blocks and each empty cell wants its own check.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Hidden%20Single"),

        [typeof(BlockLineInteractionStrategy)] = new(
            "block-line-interaction",
            "A symbol confined to one line within a block leaves that line elsewhere.",
            """
            Take one symbol and one block. If every cell of the block that could still hold it lies
            on a single row, then the block's copy of that symbol is somewhere on that row — you do
            not know where, but you know which row.

            The row already has its one copy accounted for, so the symbol can be removed from every
            cell of that row outside the block. The same argument works with a column.

            Also known as pointing: the candidates inside the block point along the line.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Block-Line%20Interaction"),

        [typeof(LineBlockInteractionStrategy)] = new(
            "line-block-interaction",
            "A symbol confined to one block within a line leaves that block elsewhere.",
            """
            The converse of the block-line interaction. Take one symbol and one row. If every cell
            of the row that could still hold it lies inside a single block, then the row's copy of
            that symbol is somewhere in that block.

            The block already has its one copy accounted for, so the symbol can be removed from
            every cell of the block outside the row. Again, the same works with a column.

            Also known as claiming, or box-line reduction: the line claims the symbol from the
            block.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Line-Block%20Interaction"),

        [typeof(NakedPairStrategy)] = new(
            "naked-pair",
            "Two cells in a house holding the same two candidates lock them up.",
            """
            If two cells of a house hold nothing but the same two candidates, those two cells take
            those two symbols between them — one each, in some order you cannot yet determine.

            You do not need to know the order. Both symbols are spoken for, so neither can appear
            anywhere else in any house that contains both cells. That is at least one house, and
            two when the pair happens to sit in the same block as well as the same line.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Naked%20Pair"),

        [typeof(HiddenPairStrategy)] = new(
            "hidden-pair",
            "Two symbols confined to the same two cells of a house evict everything else from them.",
            """
            If within one house two symbols are candidates in only the same two cells, those two
            cells must take those two symbols — there is nowhere else for either to go.

            So every other candidate can be swept out of the two cells, which usually turns them
            into a naked pair and cascades. The pattern is easy to walk past, because the two cells
            often look crowded until you clear them.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Hidden%20Pair"),

        [typeof(NakedTripleStrategy)] = new(
            "naked-triple",
            "Three cells in a house between them holding only three candidates lock them up.",
            """
            Three cells of a house whose candidates are drawn from the same three symbols take
            those three symbols between them, and the symbols can be removed from every other cell
            of any house holding all three.

            Note that no cell has to hold all three. {1,2}, {2,3} and {1,3} is a naked triple just
            as much as three cells of {1,2,3}, and it is the harder one to spot — which is why it
            pays to look at the union of the candidates rather than at any one cell.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Naked%20Triple"),

        [typeof(HiddenTripleStrategy)] = new(
            "hidden-triple",
            "Three symbols confined to the same three cells of a house evict everything else from them.",
            """
            The hidden pair with one more symbol: if three symbols of a house are candidates only
            within the same three cells, those cells take those symbols and every other candidate
            can be swept out of them.

            As with the naked triple no cell need hold all three symbols — two of the three is
            enough for a cell to belong to the pattern.

            In practice this rarely gets a turn, because clearing the same cells is usually already
            achieved by a cheaper pair or naked triple on the complementary symbols.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Hidden%20Triple"),

        [typeof(NakedQuadrupleStrategy)] = new(
            "naked-quadruple",
            "Four cells in a house between them holding only four candidates lock them up.",
            """
            The naked subset argument at size four: four cells whose candidates come from the same
            four symbols take those symbols between them, and the symbols leave the rest of any
            house containing all four cells.

            This is where naked subsets stop being worth hunting directly. In a house of nine, a
            naked quadruple leaves five cells over — and those five cells then form a hidden
            quintuple, whose complement is easier to see. The rule of thumb is to look for subsets
            no larger than half the house and let the complement handle the rest.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Naked%20Quadruple"),

        [typeof(HiddenQuadrupleStrategy)] = new(
            "hidden-quadruple",
            "Four symbols confined to the same four cells of a house evict everything else from them.",
            """
            Four symbols that are candidates only within the same four cells of a house take those
            cells, so every other candidate can be swept out of them.

            Like the hidden triple it is genuinely rare in the pipeline, because a cheaper naked
            subset on the complementary symbols reaches the same cells first. It is here for
            completeness of the family rather than because it earns its keep.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Hidden%20Quadruple"),

        [typeof(UniqueRectangleType1Strategy)] = new(
            "unique-rectangle-type-1",
            "Three corners of a deadly rectangle are bi-value; the fourth loses the pair.",
            """
            A proper Sudoku has exactly one solution, and that fact can be used as a solving tool.

            Consider four cells on two rows, two columns and two blocks, all still holding the same
            two candidates {a,b}. If the puzzle were ever solved with only those two symbols in
            those four cells, then swapping them diagonally would give a second, equally valid
            solution — every house would still hold exactly the same symbols. A puzzle with one
            solution therefore cannot end up in that position.

            In type 1 three of the corners hold nothing but {a,b} and the fourth holds them plus
            something else. That fourth corner must take one of its extra candidates, because if it
            took a or b the deadly pattern would be complete. So a and b are removed from it.

            This argument is only valid on a puzzle that really does have a unique solution — the
            engine flags such techniques so they can be excluded when that is not known.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Unique%20Rectangle%20Type%201"),

        [typeof(UniqueRectangleType2Strategy)] = new(
            "unique-rectangle-type-2",
            "Two adjacent corners carry the same one extra candidate, which then eliminates.",
            """
            The same deadly rectangle as type 1, but here two corners hold nothing but the pair
            {a,b} and the other two — sitting next to each other — hold {a,b} plus the same single
            extra candidate c.

            One of those two corners has to be c, otherwise all four cells are down to {a,b} and
            the puzzle has two solutions. You do not know which of the two it is, so c behaves
            exactly like a locked pair: any cell seeing both corners cannot hold c.

            The frame is rare, because it needs both extra corners to carry the *same* single
            extra.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Unique%20Rectangle%20Type%202"),

        [typeof(UniqueRectangleType5Strategy)] = new(
            "unique-rectangle-type-5",
            "The same as type 2, with the extra corners diagonal or three of them.",
            """
            Type 5 generalises type 2. Every corner carrying an extra candidate carries the same
            single extra c, and the rest hold nothing but the deadly pair — but now the corners
            with the extra are diagonally opposite, or there are three of them.

            The argument is unchanged: one of those corners must take c or the four cells collapse
            into the deadly pattern, so c leaves every cell that sees all of them. The adjacent
            case is left to type 2, which runs first.

            This is the rarest frame in the family. A scan of over fifteen hundred positions from
            the bundled corpora found no instance at all, so its example here is constructed.
            """,
            "https://www.sudokuwiki.org/Unique_Rectangles"),

        [typeof(UniqueRectangleType3Strategy)] = new(
            "unique-rectangle-type-3",
            "The roof of a deadly rectangle acts as one virtual cell and forms a naked subset.",
            """
            Two corners hold nothing but the deadly pair {a,b}; the other two — the roof — hold the
            pair plus a set E of extra candidates.

            At least one roof cell must take something from E, or the rectangle is deadly. So for
            the purpose of the houses the two roof cells share, they behave like a *single* cell
            whose candidates are E.

            That virtual cell can then complete an ordinary naked subset with other cells of the
            house: pair it with one more cell when E has two symbols, two more when it has three,
            and the subset's symbols leave the rest of the house.

            It is the unique rectangle family borrowing the subset argument, which is why it is
            harder to see than the earlier types but eliminates in the same familiar way.
            """,
            "https://www.sudokuwiki.org/Unique_Rectangles"),

        [typeof(UniqueRectangleType4Strategy)] = new(
            "unique-rectangle-type-4",
            "One symbol of the pair is locked into the roof, so the other leaves it.",
            """
            Again two floor corners holding nothing but {a,b} and two roof corners holding more.

            Now look at a house the two roof cells share. If one symbol of the pair — say b — is a
            candidate *only* in those two cells of that house, then b is certainly in the roof.

            Suppose a roof cell took a. Then b would be pushed into the other roof cell, and each
            floor cell would be left taking whichever of a and b its own partner did not — which is
            precisely the deadly pattern. So neither roof cell can be a, and a is removed from
            both.

            Unlike types 2, 3 and 5 this needs no particular shape of extra candidates; it is
            carried by the hidden strong link on b.
            """,
            "https://www.sudokuwiki.org/Unique_Rectangles"),

        [typeof(HiddenUniqueRectangleStrategy)] = new(
            "hidden-unique-rectangle",
            "Two hidden strong links around a rectangle eliminate from the corner opposite the bi-value one.",
            """
            One corner of the rectangle holds nothing but the deadly pair {a,b}. Look at the
            diagonally opposite corner d, and at d's row and column.

            If in both of those houses the symbol b is a candidate only in the two rectangle cells,
            then b has a strong link along each side of the rectangle at d. Suppose d were a. Then
            b would be forced into both of d's neighbouring corners, which in turn forces the
            bi-value corner to a — and the four cells hold nothing but {a,b} in the deadly
            arrangement.

            So d cannot be a, and a is removed from it. Unlike the numbered types this needs no
            corner with extra candidates at all: the whole deduction rests on the two hidden links,
            which is where the name comes from.
            """,
            "https://www.sudokuwiki.org/Hidden_Unique_Rectangles"),

        [typeof(BiValueUniversalGraveStrategy)] = new(
            "bivalue-universal-grave",
            "When every unsolved cell but one has two candidates, the odd cell out is forced.",
            """
            A grid in which every unsolved cell holds exactly two candidates has an even number of
            solutions — for every solution there is a second one obtained by swapping. A proper
            puzzle cannot be in that state, so it can never be reached.

            Suppose the grid is one candidate away: every empty cell is bi-value except a single
            cell with three. Whichever of its three candidates that cell takes, two of the choices
            would leave the grid in the forbidden state. Only the third is possible.

            Concretely: the symbol which appears three times in each of the odd cell's houses is
            the one that must go there. It is a whole-board argument, so its visual evidence is
            necessarily the one cell and its houses rather than a compact pattern.

            Like the unique rectangles it relies on the puzzle having exactly one solution.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Bivalue%20Universal%20Grave"),

        [typeof(RemotePairStrategy)] = new(
            "remote-pair",
            "A chain of cells all holding the same two candidates alternates, so its ends differ.",
            """
            Take a run of cells that all hold exactly the same two candidates {a,b}, where each
            sees the next. Along such a chain the values must alternate: if the first is a the
            second is b, the third a again, and so on.

            So any two cells an odd number of steps apart hold different symbols — between them
            they use up both a and b. Any cell seeing both of them therefore holds neither, and a
            and b are removed from it.

            It is the simplest of the chain techniques and a good place to get used to reading one,
            because every link in it is the same shape.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Remote%20Pair"),

        [typeof(TurbotFishStrategy)] = new(
            "turbot-fish",
            "Two strong links on one symbol, joined by a third house, eliminate where their far ends see each other.",
            """
            A strong link on a symbol is a house in which the symbol has exactly two possible cells:
            one of them is certainly it.

            Take two such links on the same symbol, one in a line and one in a block, joined by a
            house that contains one end of each. Those two joined ends cannot both hold the symbol.
            So at least one of the two *far* ends does — and any cell seeing both far ends cannot
            hold the symbol.

            The skyscraper and the two kites are the same argument with the three houses arranged
            differently. Turbot fish scores lowest of the four, so on this engine it usually gets
            the deduction first.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Turbot%20Fish"),

        [typeof(EmptyRectangleStrategy)] = new(
            "empty-rectangle",
            "A symbol confined to one row and one column of a block combines with a strong link.",
            """
            Inside a block, look at where one symbol can still go. If all of those cells lie on a
            single row R and a single column C of the block — while spanning at least two rows and
            two columns, or it would just be a block-line interaction — then wherever the block's
            copy of the symbol ends up, it is on R or on C.

            The name comes from the cells that are *not* on R or C: they form an empty rectangle in
            the corner of the block.

            Now add a strong link on the same symbol with one end on R, outside the block. Follow
            the line through the link's other end to where it crosses C: that cell cannot hold the
            symbol. If it did, the symbol would be off R and off C, and the block would have
            nowhere left to put it.
            """,
            "https://www.sudokuwiki.org/Empty_Rectangles"),

        [typeof(SkyScraperStrategy)] = new(
            "skyscraper",
            "Two strong links on one symbol in parallel lines, with their bases in one line.",
            """
            Take one symbol and two rows in which it has exactly two possible cells each. If two of
            those four cells — one from each row — share a column, they cannot both hold the
            symbol, since a column takes it once.

            So at least one of the other two cells, the tops of the two towers, holds it. Any cell
            seeing both tops therefore cannot, and the symbol is removed from it. The same works
            with rows and columns exchanged.

            Drawn out, the two links look like two buildings of different heights standing on a
            shared base, which is where the name comes from. It is the turbot fish argument with
            both links in parallel lines.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Skyscraper"),

        [typeof(TwoStringKiteStrategy)] = new(
            "two-string-kite",
            "A strong link in a row and one in a column meeting in a block.",
            """
            One symbol, one row and one column, each holding exactly two candidates for it. If one
            cell of the row link and one cell of the column link lie in the same block, those two
            cannot both hold the symbol.

            So one of the two far ends does — and the cell where the row through one far end meets
            the column through the other cannot hold the symbol.

            It is a turbot fish whose joining house is a block. Since the turbot fish is scored
            lower, it usually claims these positions first.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Two-String%20Kite"),

        [typeof(LongStringKiteStrategy)] = new(
            "long-string-kite",
            "A block-confined symbol plus one candidate each on a crossing row and column.",
            """
            Take a row and a column that cross. Suppose that for one symbol, all the candidates
            lying on that row and that column *inside* one particular block avoid the crossing cell
            itself, and that outside the block the symbol appears exactly once more on the row and
            exactly once more on the column.

            Then the block's copy of the symbol is on the row or on the column, so one of the two
            outside candidates is ruled out — and the cell where the lines through them cross loses
            the symbol.

            A longer-reaching cousin of the 2-string kite; it has no entry in HoDoKu's table, so it
            is scored next to its closest relative.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Long%20String%20Kite"),

        [typeof(XWingStrategy)] = new(
            "x-wing",
            "One symbol confined to the same two columns in two rows leaves those columns elsewhere.",
            """
            Take one symbol and two rows in which it is a candidate in exactly the same two
            columns. Each row needs one copy, and the two rows must use different columns — so
            between them they use both columns, one each.

            Both columns are therefore spoken for, and the symbol can be removed from every other
            cell of those two columns. The same argument runs with rows and columns exchanged.

            This is the smallest fish: two base lines covered by two cover lines. Swordfish and
            jellyfish are the same idea at three and four.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/X-Wing"),

        [typeof(SwordFishStrategy)] = new(
            "swordfish",
            "The X-Wing argument on three rows and three columns.",
            """
            Three rows in which one symbol is confined, between them, to the same three columns.
            Each row places one copy and no two can share a column, so the three copies fill the
            three columns exactly — and the symbol leaves the rest of those columns.

            An important detail: a row does not have to have candidates in all three columns. Two
            of the three is enough, and those partial rows are what make a swordfish hard to see
            compared to an X-Wing.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Swordfish"),

        [typeof(JellyFishStrategy)] = new(
            "jellyfish",
            "The X-Wing argument on four rows and four columns.",
            """
            Four base lines whose candidates for one symbol lie in the same four cover lines. The
            four copies fill the four cover lines, so the symbol leaves the rest of them.

            Four is as far as the family goes in a 9×9. A five-line fish would leave four lines
            over, and those four form a jellyfish in the other direction — so anything larger is
            already covered by a smaller one, viewed from the other side.

            In practice a jellyfish almost never gets a turn: the X-Wing, the swordfish and the
            finned fish are all cheaper and tend to reach the same positions first.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Jellyfish"),

        [typeof(FinnedXWingStrategy)] = new(
            "finned-x-wing",
            "An X-Wing spoilt by extra candidates in one block, which still eliminates nearby.",
            """
            Almost an X-Wing: two base lines whose candidates for a symbol lie in two cover lines
            except for a few extra cells — the fins — which all sit inside one block.

            Argue in two cases. Either no fin holds the symbol, in which case the X-Wing is real
            and the cover lines are emptied outside the base lines. Or a fin holds it, in which
            case the symbol leaves the rest of that fin's block.

            A cell that is in a cover line, in the fin block, and outside the base lines loses the
            symbol either way — which is the whole elimination. The reach is smaller than a clean
            X-Wing's, but the pattern is far more common.

            The sashimi variant, where a corner of the fish is missing, needs no separate handling:
            it is the same argument with fewer candidates.
            """,
            "https://www.sudokuwiki.org/Finned_X_Wing"),

        [typeof(FinnedSwordFishStrategy)] = new(
            "finned-swordfish",
            "A swordfish spoilt by extra candidates in one block.",
            """
            The finned argument at size three: three base lines that would be a swordfish but for a
            few extra candidates, all inside one block.

            Either the fins are all empty and the swordfish holds, or one of them takes the symbol
            and it leaves the rest of the fin's block. Candidates caught by both cases — in a cover
            line, in the fin block, outside the base lines — are eliminated.

            Sashimi swordfish, where a corner is missing, is the same pattern.
            """,
            "https://www.sudokuwiki.org/Finned_X_Wing"),

        [typeof(XYWingStrategy)] = new(
            "xy-wing",
            "A bi-value pivot and two bi-value pincers force a symbol into one pincer or the other.",
            """
            A pivot cell holding {x,y} sees two pincer cells holding {x,z} and {y,z}.

            The pivot is x or y. If it is x, the first pincer cannot be x, so it is z. If it is y,
            the second pincer cannot be y, so it is z. Either way one of the two pincers is z.

            So z can be removed from every cell that sees *both* pincers. Note that the two pincers
            need not see each other — only the pivot has to see each of them.

            Also called the Y-Wing. It is the three-cell member of the wing family, and the same
            deduction can be read as two almost locked sets sharing a restricted common candidate.
            """,
            "https://www.sudokuwiki.org/Y_Wing_Strategy"),

        [typeof(XYZWingStrategy)] = new(
            "xyz-wing",
            "A three-candidate pivot with two bi-value pincers; the pivot joins the pattern.",
            """
            The pivot now holds three candidates {x,y,z} and sees pincers {x,z} and {y,z}.

            The pivot is x, y or z. If it is x, the first pincer is forced to z; if it is y, the
            second is; if it is z, the pivot itself is. So one of the *three* cells holds z.

            z can therefore be removed from every cell seeing all three — which is a narrower set
            of targets than the XY-Wing's, because the pivot is now part of the pattern rather than
            merely the thing that connects it. In practice the targets sit in the block the pivot
            shares with both pincers.
            """,
            "https://www.sudokuwiki.org/XYZ_Wing"),

        [typeof(WWingStrategy)] = new(
            "w-wing",
            "Two identical bi-value cells joined by a strong link on one of their symbols.",
            """
            Two cells, not seeing each other, both holding exactly {a,b}. Find a house in which b
            has exactly two possible cells, one seeing the first cell and one seeing the second.

            One of those two is b. Whichever it is, the {a,b} cell that sees it cannot be b, so it
            is a. So at least one of the two identical cells is a — and every cell seeing both of
            them loses a.

            The shape is a mirror image of the XY-Wing: instead of a pivot in the middle joining
            two different pincers, there are two identical pincers joined by a link.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/W%20Wing"),

        [typeof(WXYZWingStrategy)] = new(
            "wxyz-wing",
            "Four cells, four candidates, split into two almost locked sets.",
            """
            Four cells holding four candidates in total — a bi-value cell plus a three-cell set, or
            two pairs — that between them form two almost locked sets sharing a restricted common
            candidate.

            The reasoning is the ALS-XZ rule: the restricted candidate fits in at most one of the
            two sets, so the other set is locked on its remaining symbols, and any other candidate
            they share is therefore placed inside one set or the other. A cell seeing every copy of
            that candidate in both sets cannot hold it.

            The three-cell wings are the XY- and XYZ-Wing, which run earlier and describe the same
            deduction in more familiar terms. This is the four-cell member.
            """,
            "https://www.sudokuwiki.org/WXYZ_Wing"),

        [typeof(SimpleColouringStrategy)] = new(
            "simple-colouring",
            "Colour one symbol's strong links alternately; one colour is entirely true.",
            """
            Fix a symbol and look only at the houses where it has exactly two possible cells. Each
            such house is a strong link, and the links join up into chains and networks.

            Colour one connected network alternately, so that linked cells always get opposite
            colours. Exactly one of the two colours is the true one — every cell of it holds the
            symbol, every cell of the other does not.

            Two things follow.

            A colour wrap: if two cells of the *same* colour see each other, that colour cannot be
            the true one, since two cells that see each other cannot both hold the symbol. The
            symbol is removed from every cell of that colour.

            A colour trap: a cell outside the network seeing both colours cannot hold the symbol,
            because one of the two colours is true and would conflict with it.

            Also called singles chains. It subsumes the X-chain, doing the same single-digit
            reasoning over a whole component at once rather than along one path.
            """,
            "https://www.sudokuwiki.org/Singles_Chains"),

        [typeof(XChainStrategy)] = new(
            "x-chain",
            "An alternating chain of strong and weak links on a single symbol.",
            """
            One symbol; a path of cells in which the links alternate between strong ("exactly one
            of these two holds it") and weak ("at most one of these two holds it"), beginning and
            ending on a strong link.

            Along such a chain, at least one of the two endpoints holds the symbol. Follow it
            through: whichever way the first cell goes, the alternation carries the consequence to
            the far end. So any cell seeing both endpoints cannot hold the symbol.

            X-chains are the single-digit case of the general alternating inference chain. On this
            engine simple colouring is scored lower and covers the same ground over whole networks,
            so the X-chain rarely gets a turn of its own.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/X-Chain"),

        [typeof(XYChainStrategy)] = new(
            "xy-chain",
            "A chain of bi-value cells whose ends share a candidate.",
            """
            A run of bi-value cells {z,a1}, {a1,a2}, … , {an,z}, where each cell sees the next and
            the first and last both hold z.

            Suppose the first cell is not z. Then it is a1, which forces the second cell off a1 and
            onto a2, and so on down the chain until the last cell is forced to z. So z sits at one
            end of the chain or the other — you just do not know which.

            Every cell seeing both ends therefore loses z.

            It is the XY-Wing extended to any length; a three-cell XY-chain *is* an XY-Wing, which
            is why those are left to the cheaper technique.
            """,
            "https://www.sudokuwiki.org/XY_Chains"),

        [typeof(DoubleImplicationChainStrategy)] = new(
            "double-implication-chain",
            "A closed loop of bi-value cells where both directions force the same conclusion.",
            """
            Take a chain of bi-value cells that closes back on itself. Start at any cell and follow
            the implications one way round the loop, then the other way. Where both directions
            force the same cell off the same candidate, that candidate is eliminated — it cannot
            survive either case, and there is no third case.

            The technique covers closed bi-value loops. The general form of this reasoning —
            forcing chains and nets over arbitrary candidates — is not implemented here.

            In the pipeline it seldom fires: the XY-chain and the wings reach its loops first.
            """,
            "https://www.ahr-sudoku.de/solving.php/technic/Double%20Implication%20Chain"),

        [typeof(ContradictionChainStrategy)] = new(
            "contradiction-chain",
            "A candidate that breaks the grid as soon as you assume it.",
            """
            Pick a candidate and suppose it is the answer. Fill in what follows using nothing
            harder than singles, locked candidates and pairs — the moves you would make without
            writing anything down. If that leaves some cell with no candidate at all, or the same
            symbol twice in one house, the supposition was impossible and the candidate goes.

            Nothing is being searched for here. The chain of consequences either runs into a wall
            or it does not, and when it does you have a proof: not "this branch looks wrong" but
            "this branch is wrong, and here is the cell that says so".

            It is the last technique in the catalogue and the dearest, so it only gets a turn once
            everything else has failed — and it makes exactly one elimination before handing back,
            because the candidate it removes usually unblocks something far cheaper.

            The restriction to easy consequences is what keeps this a technique rather than a
            search. Letting the whole catalogue propagate would find more, at the cost of the
            claim that a person could have followed it.
            """,
            "https://www.sudokuwiki.org/Forcing_Chains"),

        [typeof(AlsXzStrategy)] = new(
            "als-xz",
            "Two almost locked sets with a restricted common candidate.",
            """
            An almost locked set is n cells within one house holding n+1 candidates between them.
            Remove any one of its symbols and the set is locked: the remaining n symbols fill the n
            cells exactly.

            Take two such sets, not overlapping, with at least two candidates in common. A common
            candidate x is *restricted* when every cell holding x in one set sees every cell
            holding x in the other — so x can be in at most one of the two sets.

            That means at least one set is missing x, and a set missing one of its symbols is
            locked. So any other common candidate z must be placed inside one set or the other, and
            any cell seeing every z of both sets cannot hold z.

            This one rule is the argument behind the entire wing family. The small cases have their
            own names and run earlier; what is left here are the sets nobody named.
            """,
            "https://www.sudokuwiki.org/Almost_Locked_Sets"),
    };

    #endregion
    #region Public properties and methods

    /// <summary>Every entry, keyed by the strategy class it describes.</summary>
    public static IReadOnlyDictionary<Type, TechniqueInfo> All => _byType;

    /// <summary>The entry for a technique, or null when it has none.</summary>
    public static TechniqueInfo? TryGet(Type strategyType)
        => _byType.TryGetValue(strategyType, out var info) ? info : null;

    /// <inheritdoc cref="TryGet(Type)"/>
    public static TechniqueInfo? TryGet(ISolverStrategy strategy) => TryGet(strategy.GetType());

    /// <summary>
    /// The entry for a technique.
    /// </summary>
    /// <exception cref="KeyNotFoundException">The technique has no entry. Adding a strategy without
    /// adding one here is a mistake, and <c>TestTechniqueCatalogue</c> catches it.</exception>
    public static TechniqueInfo For(ISolverStrategy strategy)
        => TryGet(strategy) ?? throw new KeyNotFoundException(
            $"No TechniqueCatalogue entry for {strategy.GetType().Name}. Add one — see AGENTS.md.");

    /// <summary>The url-safe id of a technique.</summary>
    public static string SlugOf(ISolverStrategy strategy) => For(strategy).Slug;

    #endregion
}
