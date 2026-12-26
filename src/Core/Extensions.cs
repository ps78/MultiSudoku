using System;
using System.Numerics;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Xml.XPath;

namespace SudokuLib;

public static class Extensions
{
    /// <summary>
    /// Returns all indexes of arr where the value is equal to value
    /// </summary>
    public static IEnumerable<int> IndexWhere(this IEnumerable<int> arr, int value)
    {
        int i = 0;
        foreach (var item in arr)
        {
            if (item == value)
                yield return i;
            i++;
        }
    }

    /// <summary>
    /// The number of combinations of k elemnents out of a set of n elements
    /// 
    /// is n! / ((n-k)!k!) = n*(n-1)*(n-2)*..*(k+1) / (n-k)!
    ///  3*2*1 / 1 2*1
    /// </summary>
    /// <returns></returns>
    public static long GetCombinationCount(int n, int k)
    {
        double result = n;
        for (long i = n - 1; i >= k + 1; i--)
            result *= i;
        for (long i = n - k; i >= 2; i--)
            result /= i;
        return (long)result;
    }

    /// <summary>
    /// Returns all combination of k elements of arr
    /// </summary>
    public static List<T[]> Combinations<T>(this IEnumerable<T> arr, int k)
    {
        var a = arr.ToArray();
        var result = new List<T[]>();
        var temp = new T[k];
        BuildCombiations(a, temp, 0, a.Length - 1, 0, k, ref result);
        return result;
    }

    /// <summary>
    /// Builds combinations, used by Combinations()
    /// arr[] ---> Input Array
    /// data[] ---> Temporary array to
    /// store current combination
    /// start & end ---> Starting and
    /// Ending indexes in arr[]
    /// </summary>
    private static void BuildCombiations<T>(T[] arr, T[] data, int start, int end, int index, int k, ref List<T[]> result)
    {
        // Current combination is ready
        // to be printed, print it
        if (index == k)
        {
            var comb = new T[k];
            for (int j = 0; j < k; j++)
                comb[j] = data[j];
            result.Add(comb);
            return;
        }

        // replace index with all possible
        // elements. The condition "end-i+1 >= r-index"
        // makes sure that including one element
        // at index will make a combination with
        // remaining elements at remaining positions
        for (int i = start; i <= end &&
            end - i + 1 >= k - index; i++)
        {
            data[index] = arr[i];
            BuildCombiations(arr, data, i + 1, end, index + 1, k, ref result);
        }
    }

    /// <summary>
    /// Returns every empty cell that sees all of the given cells, excluding the given cells
    /// themselves. Used by the wing and chain strategies to find the cells an elimination
    /// applies to. Works across the overlapping grids of a MultiSudoku, because it only
    /// looks at partition membership.
    /// </summary>
    public static IEnumerable<Cell> CommonPeers(this IEnumerable<Cell> cells) => Peers(cells, null);

    /// <summary>
    /// <see cref="CommonPeers(IEnumerable{Cell})"/> narrowed to the cells that still have
    /// <paramref name="symbol"/> as a candidate, in the same order — which is what every technique
    /// wants of it, since a peer without the candidate is nothing to eliminate. Asking about the
    /// candidate first spares the visibility test for most of them.
    /// </summary>
    public static Cell[] CommonPeers(this IEnumerable<Cell> cells, Symbol symbol) => Peers(cells, symbol);

    /// <summary>
    /// The empty cells, other than the given ones, that see all of them, in the order they turn up
    /// walking the first cell's partitions — optionally only those with the candidate.
    /// </summary>
    private static Cell[] Peers(IEnumerable<Cell> cells, Symbol? symbol)
    {
        var group = cells as Cell[] ?? cells.ToArray();
        if (group.Length == 0)
            return [];

        var partitions = group[0].Partitions;
        List<Cell> result = [];
        HashSet<Cell>? met = null;

        foreach (var partition in partitions)
            foreach (var cell in partition)
            {
                if (!cell.Empty || (symbol is { } s && !cell[s]))
                    continue;

                // a cell in two of the first cell's partitions is met twice; the first time counts
                if (partitions.Count > 1 && !(met ??= []).Add(cell))
                    continue;

                if (Array.IndexOf(group, cell) >= 0)
                    continue;

                bool seesAll = true;
                foreach (var member in group)
                    if (!member.Sees(cell))
                    {
                        seesAll = false;
                        break;
                    }

                if (seesAll)
                    result.Add(cell);
            }

        return [.. result];
    }

    /// <summary>
    /// Returns Row for Column and Column for Row and None for anything else
    /// </summary>
    public static PartitionType Perpendicular(this PartitionType pt)
        => pt switch
        {
            PartitionType.Row => PartitionType.Column,
            PartitionType.Column => PartitionType.Row,
            _ => PartitionType.None
        };

    /// <summary>
    /// Converts a BitArray to a string of 0 and 1
    /// </summary>
    public static string ToBitString(this BitArray a)
    {
        var sb = new StringBuilder(a.Length);
        for (int i = 0; i < a.Length; i++)
            sb.Append(a[i] ? '1' : '0');
        return sb.ToString();
    }

    /// <summary>
    /// Returns the number of bits set in the given array
    /// </summary>
    public static int CountSet(this BitArray a)
    {
        int count = 0;
        for (int i = 0; i < a.Length; i++)
            if (a[i])
                count++;
        return count;
    }

    /// <summary>
    /// Checks if two BitArray are equal (Equals is not overloaded)
    /// </summary>
    public static bool EqualBits(this BitArray a, BitArray b)
    {
        if (a.Length != b.Length)
            return false;

        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i])
                return false;

        return true;
    }

    /// <summary>
    /// Returns the product of all numbers in the given list
    /// </summary>
    public static BigInteger BigProduct(this IEnumerable<long> numbers)
    {
        BigInteger result = 1;
        foreach (long n in numbers)
            result = result * n;
        return result;
    }

    /// <summary>
    /// Returns a map of the given items to a 0-based index that ascends with the name
    /// of the items.
    /// Names are ordered naturally, i.e. digit runs are compared by their numeric value,
    /// so that "Row 2" precedes "Row 10" (see NaturalNameComparer)
    /// </summary>
    public static Dictionary<T, int> GenerateIds<T>(this IEnumerable<T> items) where T:INamed
    {
        return items
                .OrderBy(i => i.Name, NaturalNameComparer.Instance)
                .Zip(Enumerable.Range(0, items.Count()), (i, index) => (i, index))
                .ToDictionary();
    }
}