using System.Collections.Concurrent;
using System.Threading.Channels;

namespace SudokuLib.Api.Services;

/// <summary>
/// What a shared game needs that is not a row: who is watching it right now, the gate its writes go
/// through one at a time, and the moment its clock started running.
/// <para>
/// <b>One for the process</b>, because the two players' requests arrive on different connections
/// and have to meet somewhere. There is one host — a single Pi — so somewhere is memory; a second
/// instance would need this moved into something they share, and would be the moment to.
/// </para>
/// <para>
/// <b>Nothing here has to survive a restart.</b> The board, the clock's reading and every count are
/// written to the <see cref="CoopGame"/> row on every change. What is lost is who was watching,
/// and the streams that told it are dropped by the same restart: the players reconnect and are
/// watching again.
/// </para>
/// </summary>
public class CoopHub(TimeProvider time)
{
    #region Fields

    /// <summary>
    /// How many events a watcher may fall behind by before it is cut off. A player who is that far
    /// behind is not reading their stream, and the way back is to connect again and be sent the
    /// board whole — which is what being cut off makes their client do.
    /// </summary>
    public const int WatcherCapacity = 256;

    private readonly ConcurrentDictionary<string, Room> _rooms = new(StringComparer.Ordinal);

    /// <summary>
    /// What a move on each shape is checked against, by shape. Worked out once per shape: a geometry
    /// is built from scratch every time the catalogue is asked for one, and a move asks on every tap.
    /// Safe to keep, because a shape with puzzles on it — which a shared game always is — can no
    /// longer be rearranged.
    /// </summary>
    private readonly ConcurrentDictionary<string, Shape> _shapes = new(StringComparer.Ordinal);

    #endregion
    #region Public properties and methods

    /// <summary>What time it is, by the clock this host keeps shared games on.</summary>
    public DateTimeOffset Now => time.GetUtcNow();

    /// <summary>The room a game's watchers and writes meet in, made the first time it is asked for.</summary>
    public Room RoomOf(string gameId) => _rooms.GetOrAdd(gameId, _ => new Room());

    /// <summary>A game's room if anybody has made one, without making one to find out.</summary>
    public Room? Find(string gameId) => _rooms.TryGetValue(gameId, out var room) ? room : null;

    /// <summary>
    /// Closes a game's room: every watcher's stream ends, and the room is forgotten. For a game that
    /// is over, solved or abandoned — there is nothing left to watch.
    /// </summary>
    public void Close(string gameId)
    {
        if (_rooms.TryRemove(gameId, out var room))
            room.CloseAll();
    }

    /// <summary>What a move on a shape is checked against: which grids each cell is in, and the symbols.</summary>
    public Shape ShapeOf(GeometryCatalog catalog, string geometryId) =>
        _shapes.GetOrAdd(geometryId, id =>
        {
            var geometry = catalog.GetGeometry(id);
            var grids = new IReadOnlyList<int>[geometry.Cells.Count];

            foreach (var cell in geometry.Cells)
                grids[cell.Id] = cell.GridIds;

            return new Shape(grids, geometry.Symbols.Select(s => s[0]).ToHashSet());
        });

    #endregion
    #region Nested types

    /// <summary>
    /// One game's meeting place. Its <see cref="Gate"/> is held by whoever is changing the game, so
    /// two moves arriving together are applied one after the other — and everything published is
    /// published under it, which is what keeps every watcher's events in the order they happened.
    /// </summary>
    public sealed class Room
    {
        private readonly List<Watcher> _watchers = [];

        /// <summary>Held while the game is read, changed and its change handed out.</summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>
        /// When the clock last started counting, or null while nobody is watching. The row holds what
        /// it had counted before then; the two together are the reading.
        /// </summary>
        public DateTimeOffset? RunningSince { get; set; }

        /// <summary>Who is watching, each once however many screens they have it open on.</summary>
        public IReadOnlyList<string> Present
        {
            get
            {
                lock (_watchers)
                    return [.. _watchers.Select(w => w.PlayerId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            }
        }

        /// <summary>Starts somebody watching. Nothing is sent to them until something is published.</summary>
        public Watcher Add(string playerId)
        {
            var watcher = new Watcher(playerId, Channel.CreateBounded<CoopEventDto>(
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
        /// Hands an event to everybody watching, except <paramref name="except"/>. A watcher whose
        /// queue is full is cut off rather than allowed to miss one quietly: an event skipped is a
        /// board drawn wrong, and an ended stream is one the client opens again.
        /// </summary>
        public void Publish(CoopEventDto change, Watcher? except = null)
        {
            lock (_watchers)
            {
                foreach (var watcher in _watchers)
                {
                    if (watcher == except) continue;

                    if (!watcher.Channel.Writer.TryWrite(change))
                        watcher.Channel.Writer.TryComplete();
                }
            }
        }

        internal void CloseAll()
        {
            lock (_watchers)
            {
                foreach (var watcher in _watchers)
                    watcher.Channel.Writer.TryComplete();

                _watchers.Clear();
            }
        }
    }

    /// <summary>One open stream: whose it is, and the events waiting to be sent down it.</summary>
    public sealed class Watcher(string playerId, Channel<CoopEventDto> channel)
    {
        public string PlayerId { get; } = playerId;

        internal Channel<CoopEventDto> Channel { get; } = channel;

        /// <summary>What has been published to this watcher and not read yet, in order.</summary>
        public ChannelReader<CoopEventDto> Events => Channel.Reader;
    }

    /// <summary>
    /// What a move on one shape is checked against.
    /// </summary>
    /// <param name="GridsByCell">Every grid each cell belongs to, by cell id.</param>
    /// <param name="Symbols">The characters a value or a mark may be.</param>
    public sealed record Shape(IReadOnlyList<IReadOnlyList<int>> GridsByCell, IReadOnlySet<char> Symbols);

    #endregion
}
