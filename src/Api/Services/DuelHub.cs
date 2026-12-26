using System.Collections.Concurrent;
using System.Threading.Channels;

namespace SudokuLib.Api.Services;

/// <summary>
/// What a duel needs that is not a row: who is watching it right now, and the gate its writes go
/// through one at a time.
/// <para>
/// <b>One for the process</b>, for the reason <see cref="CoopHub"/> is: the two players' reports
/// arrive on different connections and have to meet somewhere, and there is one host. Nothing here
/// has to survive a restart — every change is written to the <see cref="Duel"/> row first, and a
/// player whose stream a restart drops connects again and is sent the duel whole.
/// </para>
/// </summary>
public class DuelHub(TimeProvider time)
{
    #region Fields

    /// <summary>
    /// How many events a watcher may fall behind by before it is cut off. Every event is the whole
    /// duel, so one that is cut off loses nothing by connecting again.
    /// </summary>
    public const int WatcherCapacity = 64;

    private readonly ConcurrentDictionary<string, Room> _rooms = new(StringComparer.Ordinal);

    /// <summary>The characters a value may be, by shape. Safe to keep: a shape with puzzles on it cannot change.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlySet<char>> _symbols = new(StringComparer.Ordinal);

    #endregion
    #region Public properties and methods

    /// <summary>What time it is, by the clock this host keeps duels on.</summary>
    public DateTimeOffset Now => time.GetUtcNow();

    /// <summary>The room a duel's watchers and writes meet in, made the first time it is asked for.</summary>
    public Room RoomOf(string duelId) => _rooms.GetOrAdd(duelId, _ => new Room());

    /// <summary>A duel's room if anybody has made one, without making one to find out.</summary>
    public Room? Find(string duelId) => _rooms.TryGetValue(duelId, out var room) ? room : null;

    /// <summary>Forgets a room nobody is watching any more. It is made again by the next request.</summary>
    public void Forget(string duelId, Room room)
    {
        if (room.Watching == 0)
            _rooms.TryRemove(new KeyValuePair<string, Room>(duelId, room));
    }

    /// <summary>The characters a value on this shape may be.</summary>
    public IReadOnlySet<char> SymbolsOf(GeometryCatalog catalog, string geometryId) =>
        _symbols.GetOrAdd(geometryId, id => catalog.GetGeometry(id).Symbols.Select(s => s[0]).ToHashSet());

    #endregion
    #region Nested types

    /// <summary>
    /// One duel's meeting place. Its <see cref="Gate"/> is held while the duel is read, changed and
    /// handed out, so two reports arriving together are judged one after the other — which is what
    /// makes "first" mean something when both boards fill in the same second.
    /// </summary>
    public sealed class Room
    {
        private readonly List<Watcher> _watchers = [];

        /// <summary>Held while the duel is read, changed and its change handed out.</summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>How many streams are open on it.</summary>
        public int Watching
        {
            get
            {
                lock (_watchers)
                    return _watchers.Count;
            }
        }

        /// <summary>Starts somebody watching.</summary>
        public Watcher Add(string playerId)
        {
            var watcher = new Watcher(playerId, Channel.CreateBounded<DuelDto>(
                new BoundedChannelOptions(WatcherCapacity) { SingleReader = true }));

            lock (_watchers)
                _watchers.Add(watcher);

            return watcher;
        }

        /// <summary>Stops somebody watching. Saying so twice is harmless.</summary>
        public void Remove(Watcher watcher)
        {
            lock (_watchers)
                _watchers.Remove(watcher);

            watcher.Channel.Writer.TryComplete();
        }

        /// <summary>
        /// Hands the duel as it now stands to everybody watching. A watcher whose queue is full is cut
        /// off, and its client connects again and is sent it whole.
        /// </summary>
        public void Publish(DuelDto duel)
        {
            lock (_watchers)
            {
                foreach (var watcher in _watchers)
                {
                    if (!watcher.Channel.Writer.TryWrite(duel))
                        watcher.Channel.Writer.TryComplete();
                }
            }
        }
    }

    /// <summary>One open stream: whose it is, and the events waiting to be sent down it.</summary>
    public sealed class Watcher(string playerId, Channel<DuelDto> channel)
    {
        public string PlayerId { get; } = playerId;

        internal Channel<DuelDto> Channel { get; } = channel;

        /// <summary>What has been published to this watcher and not read yet, in order.</summary>
        public ChannelReader<DuelDto> Events => Channel.Reader;
    }

    #endregion
}
