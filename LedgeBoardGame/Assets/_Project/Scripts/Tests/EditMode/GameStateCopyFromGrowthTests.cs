using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Magi.LedgeBoardGame.Models;

namespace Magi.LedgeBoardGame.Tests.EditMode
{
    /// Covers GameState.CopyFrom's grow-to-match behavior used by the JIP
    /// (join-in-progress) path: a client that configured a placeholder seat
    /// count receives an authoritative SpecGameState with a larger roster,
    /// and CopyFrom must append the missing Players/Boards so rotation,
    /// win-checks, and board iteration see the full set. Never shrinks —
    /// the server pre-populates MaxSeats at session open and only flips
    /// IsConnected flags thereafter.
    [TestFixture]
    public class GameStateCopyFromGrowthTests
    {
        [Test]
        public void CopyFrom_LargerRoster_AppendsMissingPlayersAndBoards()
        {
            var small = new GameState(Player.BuildDefaultRoster(2, initiallyConnected: true), null);
            var large = new GameState(Player.BuildDefaultRoster(6, initiallyConnected: false), null);

            small.CopyFrom(large);

            Assert.AreEqual(6, small.Players.Count, "Players should grow to match source");
            Assert.AreEqual(6, small.Boards.Count, "Boards should grow to match source");
            for (int i = 0; i < 6; i++)
            {
                Assert.AreEqual(i + 1, small.Players[i].Id, $"Player[{i}] Id");
                Assert.AreEqual(i, small.Players[i].BoardId, $"Player[{i}] BoardId");
                Assert.IsFalse(small.Players[i].IsConnected, $"Player[{i}] IsConnected mirrors source");
                Assert.AreEqual(i, small.Boards[i].BoardId, $"Board[{i}] BoardId");
                Assert.AreEqual(i + 1, small.Boards[i].PlayerId, $"Board[{i}] PlayerId");
            }
        }

        [Test]
        public void CopyFrom_LargerRoster_RebuildsCrossBoardLedgeEdgesForNewBoards()
        {
            var small = new GameState(Player.BuildDefaultRoster(2), null);
            var large = new GameState(Player.BuildDefaultRoster(6), null);

            small.CopyFrom(large);

            // Cross-board edges are derived from every Board. After growth the
            // edge map must reference the new boards, otherwise cross-ledge
            // traversal from any new board would silently return no targets.
            foreach (var kvp in large.CrossBoardLedgeEdges)
            {
                Assert.That(small.CrossBoardLedgeEdges.ContainsKey(kvp.Key), $"color {kvp.Key} missing");
                Assert.AreEqual(kvp.Value.Count, small.CrossBoardLedgeEdges[kvp.Key].Count,
                    $"edge count mismatch for color {kvp.Key}");
            }
            // Sanity: at least one edge references board id 5 (post-growth).
            bool anyReferencesGrownBoard = small.CrossBoardLedgeEdges.Values
                .SelectMany(list => list)
                .Any(e => e.From.BoardId == 5 || e.To.BoardId == 5);
            Assert.IsTrue(anyReferencesGrownBoard, "Expected cross-board edges to reference grown boards");
        }

        [Test]
        public void CopyFrom_SmallerRoster_DoesNotShrink()
        {
            var large = new GameState(Player.BuildDefaultRoster(4), null);
            var small = new GameState(Player.BuildDefaultRoster(2), null);

            large.CopyFrom(small);

            // Grow-only policy: server never shrinks rosters within a session,
            // so we don't bother implementing shrink. If the policy ever
            // changes this assertion documents the current contract.
            Assert.AreEqual(4, large.Players.Count);
            Assert.AreEqual(4, large.Boards.Count);
        }

        [Test]
        public void CopyFrom_MirrorsIsConnectedFlagsOnExistingSeats()
        {
            var source = new GameState(Player.BuildDefaultRoster(4, initiallyConnected: false), null);
            var target = new GameState(Player.BuildDefaultRoster(4, initiallyConnected: false), null);
            source.Players[0].IsConnected = true;
            source.Players[2].IsConnected = true;

            target.CopyFrom(source);

            Assert.IsTrue(target.Players[0].IsConnected);
            Assert.IsFalse(target.Players[1].IsConnected);
            Assert.IsTrue(target.Players[2].IsConnected);
            Assert.IsFalse(target.Players[3].IsConnected);
        }

        [Test]
        public void CopyFrom_Roundtrip_ViaFromSpecState_GrowsRosterIdentically()
        {
            // Simulate the ApplyServerState path: FromSpecState inflates the
            // authoritative snapshot, then CopyFrom pushes it into the live
            // _gameState. The client started with 2 seats; server announces 6.
            var client = new GameState(Player.BuildDefaultRoster(2, initiallyConnected: true), null);
            var serverGame = new GameState(Player.BuildDefaultRoster(6, initiallyConnected: false), null);
            serverGame.Players[0].IsConnected = true;

            var spec = serverGame.ToSpecState();
            var inflated = GameState.FromSpecState(spec);
            client.CopyFrom(inflated);

            Assert.AreEqual(6, client.Players.Count);
            Assert.AreEqual(6, client.Boards.Count);
            Assert.IsTrue(client.Players[0].IsConnected);
            for (int i = 1; i < 6; i++)
                Assert.IsFalse(client.Players[i].IsConnected, $"Player[{i}] should be disconnected");
        }

        // -- Existing-seat identity reconciliation (F4) -------------------

        /// The defect: CopyFrom's grow-to-match branch copied every seat field
        /// (including Name) when APPENDING a seat, but the reconciliation loop
        /// for seats the client already had refreshed only IsEliminated and
        /// IsConnected. A full authoritative snapshot carrying a renamed seat
        /// therefore landed on newly grown seats and was silently dropped for
        /// every pre-existing one, so the HUD kept rendering the stale
        /// "PlayerN" placeholder for already-known seats.
        [Test]
        public void CopyFrom_ExistingSeats_AdoptAuthoritativeName()
        {
            var client = new GameState(Player.BuildDefaultRoster(4), null);
            var server = new GameState(Player.BuildDefaultRoster(4), null);
            server.Players[1].Name = "Lake";
            server.Players[3].Name = "Ada";

            client.CopyFrom(server);

            Assert.AreEqual("Lake", client.Players[1].Name, "Existing seat 1 should adopt the snapshot name");
            Assert.AreEqual("Ada", client.Players[3].Name, "Existing seat 3 should adopt the snapshot name");
            Assert.AreEqual("Player1", client.Players[0].Name, "Untouched seats keep their name");
        }

        /// Growth and reconciliation must agree about the field set. One
        /// snapshot that both renames a known seat and announces new seats has
        /// to carry names on both sides of that boundary.
        [Test]
        public void CopyFrom_MixedGrowthAndReconciliation_CarriesNamesOnBothPaths()
        {
            var client = new GameState(Player.BuildDefaultRoster(2), null);
            var server = new GameState(Player.BuildDefaultRoster(5), null);
            server.Players[0].Name = "Known";
            server.Players[4].Name = "Appended";

            client.CopyFrom(server);

            Assert.AreEqual(5, client.Players.Count);
            Assert.AreEqual("Known", client.Players[0].Name, "Reconciled seat name");
            Assert.AreEqual("Appended", client.Players[4].Name, "Grown seat name");
        }

        [Test]
        public void CopyFrom_ExistingSeats_AdoptAuthoritativeIsHumanAndKeepBoardId()
        {
            var client = new GameState(Player.BuildDefaultRoster(3), null);
            var server = new GameState(Player.BuildDefaultRoster(3), null);
            server.Players[2].IsHuman = false;
            // Perturb the client's seat->board mapping so the assertion below
            // actually exercises the copy. With both rosters built identically
            // it passed even when CopyFrom omitted BoardId entirely.
            client.Players[1].BoardId = 99;
            client.Players[2].BoardId = 99;

            client.CopyFrom(server);

            Assert.IsFalse(client.Players[2].IsHuman, "IsHuman is part of a full-snapshot apply");
            for (int i = 0; i < 3; i++)
                Assert.AreEqual(i, client.Players[i].BoardId, $"Player[{i}] BoardId stays authoritative");
        }

        /// Reconciliation mutates the existing Player instances rather than
        /// replacing list entries: HUD widgets and board views cache Player
        /// references, so swapping instances per snapshot would strand them on
        /// detached objects.
        [Test]
        public void CopyFrom_ExistingSeats_PreserveInstanceIdentity()
        {
            var client = new GameState(Player.BuildDefaultRoster(3), null);
            var server = new GameState(Player.BuildDefaultRoster(3), null);
            server.Players[0].Name = "Renamed";
            var cachedSeatZero = client.Players[0];

            client.CopyFrom(server);

            Assert.AreSame(cachedSeatZero, client.Players[0], "Seat instance should be updated in place");
            Assert.AreEqual("Renamed", cachedSeatZero.Name, "The cached reference must see the new name");
        }

        /// The real network path: ToSpecState -> FromSpecState -> CopyFrom.
        /// A rename echoed through an authoritative snapshot has to reach a
        /// seat the client already knew about.
        [Test]
        public void CopyFrom_ViaSpecStateRoundTrip_PropagatesRenameToKnownSeat()
        {
            var client = new GameState(Player.BuildDefaultRoster(4, initiallyConnected: true), null);
            var server = new GameState(Player.BuildDefaultRoster(4, initiallyConnected: false), null);
            server.Players[2].Name = "Renamed-Over-Wire";
            server.Players[2].IsConnected = true;

            var inflated = GameState.FromSpecState(server.ToSpecState());
            client.CopyFrom(inflated);

            Assert.AreEqual("Renamed-Over-Wire", client.Players[2].Name);
            Assert.IsTrue(client.Players[2].IsConnected, "Presence still reconciles as before");
            Assert.IsFalse(client.Players[0].IsConnected, "Unrelated seats keep snapshot presence");
        }

        /// Player.CopyFrom is the single definition both CopyFrom branches use.
        [Test]
        public void PlayerCopyFrom_CopiesEveryPersistedSeatField()
        {
            var target = new Player(1, "Stale", 0);
            var source = new Player(7, "Fresh", 3)
            {
                IsEliminated = true,
                IsHuman = false,
                IsConnected = false
            };

            target.CopyFrom(source);

            Assert.AreEqual(7, target.Id);
            Assert.AreEqual("Fresh", target.Name);
            Assert.AreEqual(3, target.BoardId);
            Assert.IsTrue(target.IsEliminated);
            Assert.IsFalse(target.IsHuman);
            Assert.IsFalse(target.IsConnected);
        }

        [Test]
        public void PlayerCopyFrom_NullSource_LeavesTargetUnchanged()
        {
            var target = new Player(2, "Keep", 1);

            target.CopyFrom(null);

            Assert.AreEqual(2, target.Id);
            Assert.AreEqual("Keep", target.Name);
            Assert.AreEqual(1, target.BoardId);
        }
    }
}
