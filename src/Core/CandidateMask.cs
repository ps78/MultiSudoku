using System.Numerics;

namespace SudokuLib;

/// <summary>
/// Small sets — the candidates of a cell, the lines a pattern touches — packed into one word, for
/// the comparisons the techniques make by the thousand.
/// <para>
/// A mask is only ever a quick way of saying <i>no</i>: a technique rules a combination out with
/// one before running its own exact test on whatever is left, and never accepts one on the
/// strength of a mask alone. So a mask can make a technique faster but cannot change what it
/// finds, or in what order.
/// </para>
/// <para>
/// A word holds 64 members, which is also the ceiling of the brute-force solver's state
/// (<see cref="SimpleMultiSolver.State"/>). A technique asks <see cref="Fits"/> once and, on a board
/// past it, skips the shortcut and runs its exact test on everything, as it did before masks.
/// </para>
/// </summary>
internal static class CandidateMask
{
    /// <summary>The most members a mask can hold exactly.</summary>
    public const int Capacity = 64;

    /// <summary>Whether a set drawn from <paramref name="members"/> things fits in a mask.</summary>
    public static bool Fits(int members) => members <= Capacity;

    /// <summary>How many members a mask holds.</summary>
    public static int Count(ulong mask) => BitOperations.PopCount(mask);

    /// <summary>The mask holding member <paramref name="index"/> (0-based) alone.</summary>
    public static ulong Bit(int index) => 1UL << index;

    /// <exception cref="NotSupportedException">The set is too large for a mask.</exception>
    public static void Require(int members)
    {
        if (!Fits(members))
            throw new NotSupportedException(
                $"A mask holds at most {Capacity} members, and {members} were asked for. " +
                $"Check {nameof(Fits)} before taking a shortcut.");
    }
}
