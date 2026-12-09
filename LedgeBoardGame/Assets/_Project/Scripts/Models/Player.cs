using System;
using System.Collections.Generic;

namespace Magi.LedgeBoardGame.Models
{
    [Serializable]
    public class Player
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public int BoardId { get; set; }
        public bool IsEliminated { get; set; }
        public bool IsHuman { get; set; }
        // JIP/LIP presence: true while a real client owns this seat. Network
        // sessions start every seat at false and flip on WebSocket attach;
        // hot-seat/Local mode treats all seats as present. Turn rotation
        // and win-condition checks must consult this alongside IsEliminated.
        public bool IsConnected { get; set; }

        public Player()
        {
            IsHuman = true;
            IsConnected = true;
        }

        public Player(int id, string name, int boardId)
        {
            Id = id;
            Name = name;
            BoardId = boardId;
            IsHuman = true;
            IsEliminated = false;
            IsConnected = true;
        }

        /// Canonical per-seat player construction shared by both the local
        /// GameController path and the server-side LedgeGameModule. Keeping
        /// the construction in one place is a hard correctness requirement
        /// for shadow-mode hash comparison: any divergence in Name or
        /// BoardId would land in the initial SpecGameState JSON, which
        /// would land in the hash, and every shadow submission would log
        /// a divergence from the very first action. BoardId = seat index
        /// (0-based) matches the historical construction
        /// `new Player(id, "PlayerN", boardIndex)` the scene has been
        /// running with.
        ///
        /// initiallyConnected defaults to true for hot-seat/Local callers
        /// that never had presence semantics. Network-mode callers (server
        /// LedgeGameModule and the network-mode GameController.Start path)
        /// must pass false so every seat starts unclaimed; the first
        /// WebSocket attach on a seat flips it true via an echoed state
        /// mutation. Client and server must agree on this argument or the
        /// initial-state hash will diverge.
        public static List<Player> BuildDefaultRoster(int seatCount, bool initiallyConnected = true)
        {
            var players = new List<Player>(seatCount);
            for (int i = 0; i < seatCount; i++)
            {
                int playerId = i + 1;
                players.Add(new Player(playerId, "Player" + playerId, i) { IsConnected = initiallyConnected });
            }
            return players;
        }

        /// Copies every persisted seat field from an authoritative source onto
        /// this instance, in place. Used by both branches of
        /// GameState.CopyFrom — the grow-to-match branch that appends new seats
        /// and the reconciliation loop that refreshes seats the client already
        /// knows about — so the two can never disagree about which fields a
        /// full-snapshot apply carries. Before this existed the reconciliation
        /// loop copied only IsEliminated/IsConnected, so a server-side rename
        /// (or any BoardId/IsHuman correction) landed on freshly grown seats
        /// but silently never reached pre-existing ones.
        ///
        /// In place rather than replacing the list element: views and HUD
        /// widgets cache Player references, so swapping instances on every
        /// snapshot would strand them on a detached object.
        public void CopyFrom(Player other)
        {
            if (other == null) return;

            Id = other.Id;
            Name = other.Name;
            BoardId = other.BoardId;
            IsHuman = other.IsHuman;
            IsEliminated = other.IsEliminated;
            IsConnected = other.IsConnected;
        }

        public override string ToString()
        {
            var status = IsEliminated ? " (Eliminated)" : "";
            return $"Player {Id}: {Name}{status}";
        }
    }
}