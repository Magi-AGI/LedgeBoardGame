using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using Magi.LedgeBoardGame.Models;
using Magi.LedgeBoardGame.Rules;

namespace Magi.LedgeBoardGame.Tests.EditMode
{
    /// Clash-resolution parity between the Local and Network stack-move paths
    /// (F6).
    ///
    /// A Clear result means the entering counter annihilated 1-to-1 with an
    /// opposing counter and did NOT land, so the mover never arrived at the
    /// destination. Two consequences follow, and they have to agree:
    ///   1. Rules layer: a Clear move confers no control over its destination
    ///      (GameRules.IsSpaceControlled).
    ///   2. Controller layer: a hop where nothing of the mover's landed
    ///      terminates the chain, because you cannot continue a path from a
    ///      space you did not reach.
    ///
    /// ExecuteStackMoveNetwork enforced (2) by counting landings. The Local
    /// path only counted *successful MoveToken calls* (hopLight + hopDark),
    /// which includes counters that cleared, so a local multi-hop chain walked
    /// on from an unreached space — and then read its next carried count off a
    /// stack holding the opponent's surviving counters. Both paths now share
    /// GameRules.MoveLanded.
    [TestFixture]
    public class ClashResolutionParityTests
    {
        private GameRules _rules;
        private GameState _gameState;

        [SetUp]
        public void Setup()
        {
            _rules = new GameRules(null);
            _gameState = new GameState(new List<Player>
            {
                new Player(1, "Player1", 0),
                new Player(2, "Player2", 1)
            }, null);
            _gameState.CurrentPhase = GamePhase.Movement;
            _gameState.CurrentPlayerId = 1;

            // Linear adjacency 1 - 2 - 3 on the ENEMY board (board 1, owned by
            // player 2) so control has to be earned by landing rather than
            // granted by board ownership.
            var enemy = _gameState.GetBoard(1);
            for (int i = 1; i <= 4; i++)
                enemy.SpaceMetadata[i] = new SpaceMeta(SpaceType.InnerBridge, 1, i - 1);
            enemy.Adjacency[1] = new List<int> { 2 };
            enemy.Adjacency[2] = new List<int> { 1, 3 };
            enemy.Adjacency[3] = new List<int> { 2, 4 };
            enemy.Adjacency[4] = new List<int> { 3 };
        }

        // -- The shared predicate -----------------------------------------

        [Test]
        public void MoveLanded_ClearResult_IsNotLanded()
        {
            var move = new Move(new SpaceId(1, 1), new SpaceId(1, 2), Tone.Light)
            {
                Result = MoveResult.Clear
            };

            Assert.IsFalse(GameRules.MoveLanded(move));
        }

        [Test]
        public void MoveLanded_LockAndStackResults_AreLanded()
        {
            var locked = new Move(new SpaceId(1, 1), new SpaceId(1, 2), Tone.Light)
            {
                Result = MoveResult.Lock
            };
            var stacked = new Move(new SpaceId(1, 1), new SpaceId(1, 2), Tone.Light)
            {
                Result = MoveResult.Stack
            };

            Assert.IsTrue(GameRules.MoveLanded(locked), "Lock lands a counter");
            Assert.IsTrue(GameRules.MoveLanded(stacked), "Stack lands a counter");
        }

        [Test]
        public void MoveLanded_NullMove_IsNotLanded()
        {
            // A null Move is a rules-rejected call: nothing moved, nothing landed.
            Assert.IsFalse(GameRules.MoveLanded(null));
        }

        // -- Premise: a 1-to-1 clash really does report Clear ---------------

        [Test]
        public void ResolveEntry_SingleCounterIntoOpposingStack_ReportsClear()
        {
            var stack = new TokenStack(0, 3, Tone.Dark);

            var result = stack.ResolveEntry(Tone.Light, 1);

            Assert.AreEqual(MoveResult.Clear, result);
            Assert.AreEqual(0, stack.LightCount, "The entering counter did not survive");
            Assert.AreEqual(2, stack.DarkCount, "One opposing counter was annihilated");
        }

        // -- Rules invariant: Clear confers no control ----------------------

        /// The destination still holds the opponent's surviving counters after
        /// a clash, so this is specifically about control, not emptiness.
        [Test]
        public void ClashOnlyArrival_ConfersNoControl_SoChainCannotContinue()
        {
            var enemy = _gameState.GetBoard(1);
            enemy.SetStack(1, new TokenStack(0, 2, Tone.Dark));
            _gameState.CurrentTurnMoves.Add(
                new Move(new SpaceId(0, 0), new SpaceId(1, 1), Tone.Light)
                {
                    Result = MoveResult.Clear
                });

            Assert.IsFalse(
                _rules.CanMoveToken(_gameState, new SpaceId(1, 1), new SpaceId(1, 2), Tone.Dark),
                "A Clear arrival means the mover never reached space 1, so it controls nothing there");
        }

        [Test]
        public void LandedArrival_ConfersControl_SoChainContinues()
        {
            var enemy = _gameState.GetBoard(1);
            enemy.SetStack(1, new TokenStack(0, 2, Tone.Dark));
            _gameState.CurrentTurnMoves.Add(
                new Move(new SpaceId(0, 0), new SpaceId(1, 1), Tone.Light)
                {
                    Result = MoveResult.Stack
                });

            Assert.IsTrue(
                _rules.CanMoveToken(_gameState, new SpaceId(1, 1), new SpaceId(1, 2), Tone.Dark),
                "A landed arrival earns control of the destination");
        }

        /// End-to-end through the rules layer: a real MoveToken that clashes
        /// records Clear, and the follow-on hop from that space is refused.
        [Test]
        public void RealMoveToken_ClashThenContinue_SecondHopIsRefused()
        {
            var enemy = _gameState.GetBoard(1);
            // Space 1 is already controlled by a prior landing so the first hop
            // is legal; space 2 holds opposing counters for it to clash into.
            enemy.SetStack(1, new TokenStack(2, 0, Tone.Light));
            enemy.SetStack(2, new TokenStack(0, 3, Tone.Dark));
            _gameState.CurrentTurnMoves.Add(
                new Move(new SpaceId(0, 0), new SpaceId(1, 1), Tone.Light)
                {
                    Result = MoveResult.Stack
                });

            var first = _rules.MoveToken(_gameState, new SpaceId(1, 1), new SpaceId(1, 2), Tone.Light);

            Assert.IsNotNull(first, "The hop itself is legal");
            Assert.AreEqual(MoveResult.Clear, first.Result, "It clashed 1-to-1");
            Assert.IsFalse(GameRules.MoveLanded(first), "So nothing of the mover's landed");

            // The controller's loop breaks here. The rules layer independently
            // refuses the continuation, which is the invariant the break mirrors.
            Assert.IsFalse(
                _rules.CanMoveToken(_gameState, new SpaceId(1, 2), new SpaceId(1, 3), Tone.Dark),
                "A clash-only hop must not let the chain continue from space 2");
        }

        /// Guards the trap the Local path fell into: after a clash the
        /// destination stack belongs to the OPPONENT, so a path that walked on
        /// would carry the opponent's counters forward.
        [Test]
        public void AfterClashOnlyHop_DestinationStackIsOpponentsNotMovers()
        {
            var enemy = _gameState.GetBoard(1);
            enemy.SetStack(1, new TokenStack(2, 0, Tone.Light));
            enemy.SetStack(2, new TokenStack(0, 3, Tone.Dark));
            _gameState.CurrentTurnMoves.Add(
                new Move(new SpaceId(0, 0), new SpaceId(1, 1), Tone.Light)
                {
                    Result = MoveResult.Stack
                });

            _rules.MoveToken(_gameState, new SpaceId(1, 1), new SpaceId(1, 2), Tone.Light);
            var landedOn = enemy.GetStack(2);

            Assert.AreEqual(0, landedOn.LightCount, "None of the mover's counters are there");
            Assert.AreEqual(2, landedOn.DarkCount, "What remains is the opponent's");
        }

        /// The own-board case the enemy-board test above cannot reach.
        /// GameRules.IsSpaceControlled always grants control of your OWN board,
        /// so the rules layer does NOT refuse the continuation here — the
        /// controller's landed guard is the only thing stopping the chain. This
        /// is the trap: after a clash-only hop the destination holds the
        /// OPPONENT's surviving counters, and a chain that walked on would pick
        /// those up and carry them forward as if they were the mover's.
        [Test]
        public void OwnBoard_ClashOnlyHop_RulesStillAllowContinuation_SoGuardIsLoadBearing()
        {
            var own = _gameState.GetBoard(0);
            for (int i = 1; i <= 4; i++)
                own.SpaceMetadata[i] = new SpaceMeta(SpaceType.InnerBridge, 1, i - 1);
            own.Adjacency[1] = new List<int> { 2 };
            own.Adjacency[2] = new List<int> { 1, 3 };
            own.Adjacency[3] = new List<int> { 2 };

            // 2 Light over a Light bottom: the lock invariant reserves the
            // bottom counter, so exactly one is movable (TokenStack.CanMove).
            own.SetStack(1, new TokenStack(2, 0, Tone.Light));
            own.SetStack(2, new TokenStack(0, 3, Tone.Dark));

            var first = _rules.MoveToken(_gameState, new SpaceId(0, 1), new SpaceId(0, 2), Tone.Light);

            Assert.IsNotNull(first, "The hop itself is legal");
            Assert.AreEqual(MoveResult.Clear, first.Result, "It clashed 1-to-1");
            Assert.IsFalse(GameRules.MoveLanded(first), "Nothing of the mover's landed");

            var landedOn = own.GetStack(2);
            Assert.AreEqual(0, landedOn.LightCount, "None of the mover's counters are there");
            Assert.AreEqual(2, landedOn.DarkCount, "The survivors are the opponent's");

            // On the mover's own board the rules layer permits the next hop, so
            // only the controller's MoveLanded guard prevents the chain from
            // carrying the opponent's 2 Dark counters onward.
            Assert.IsTrue(
                _rules.CanMoveToken(_gameState, new SpaceId(0, 2), new SpaceId(0, 3), Tone.Dark),
                "Own-board control is granted by ownership, so the rules do not refuse here");
        }

        // -- Local/Network structural parity -------------------------------

        /// The two execution paths are private methods on a MonoBehaviour, so
        /// this asserts the guard's presence structurally rather than by
        /// driving a scene. It exists because the divergence it prevents was
        /// invisible to every behavioural test: both paths compiled, both ran,
        /// and only the Network one checked landings. If these methods are ever
        /// unified into one implementation, delete this test.
        [Test]
        public void BothExecutionPaths_ShareTheLandedGuard()
        {
            var source = Path.Combine(
                Application.dataPath, "_Project", "Scripts", "Scripts", "GameController.cs");
            Assert.IsTrue(File.Exists(source), $"Expected GameController at {source}");
            var text = File.ReadAllText(source);

            int localIndex = text.IndexOf("private void ExecuteStackMove(", System.StringComparison.Ordinal);
            int networkIndex = text.IndexOf("private void ExecuteStackMoveNetwork(", System.StringComparison.Ordinal);
            Assert.Greater(localIndex, -1, "Local execution path not found");
            Assert.Greater(networkIndex, -1, "Network execution path not found");
            Assert.Less(localIndex, networkIndex, "Expected Local to precede Network in the file");

            var localBody = text.Substring(localIndex, networkIndex - localIndex);
            var networkBody = text.Substring(networkIndex);

            Assert.That(localBody, Does.Contain("landedLight + landedDark == 0"),
                "The Local path must terminate the chain on a clash-only hop");
            Assert.That(networkBody, Does.Contain("landedLight + landedDark == 0"),
                "The Network path must terminate the chain on a clash-only hop");

            Assert.AreEqual(2, Regex.Matches(localBody, @"GameRules\.MoveLanded\(").Count,
                "Local should classify both tones through the shared predicate");
            Assert.AreEqual(2, Regex.Matches(networkBody, @"GameRules\.MoveLanded\(").Count,
                "Network should classify both tones through the shared predicate");

            Assert.That(localBody, Does.Not.Contain("Result != MoveResult.Clear"),
                "Local must not re-derive the landed test inline");
            Assert.That(networkBody, Does.Not.Contain("Result != MoveResult.Clear"),
                "Network must not re-derive the landed test inline");
        }

        /// Ordering guard for the presentation regression the landed break
        /// originally introduced. A clash-only hop IS traversed: the counters
        /// left hopOrigin and resolved at hopTarget. Only the *continuation* is
        /// forbidden. So the progress/endpoint assignments must happen BEFORE
        /// the landed break, otherwise the move logs and animates as a
        /// zero-distance "from → from" on the source tile.
        ///
        /// This stays structural for the same reason as the test above (both
        /// paths are private MonoBehaviour methods), but it pins placement
        /// rather than mere presence, which is what the earlier version missed.
        [Test]
        public void BothExecutionPaths_AdvanceTheEndpointBeforeTheLandedBreak()
        {
            var source = Path.Combine(
                Application.dataPath, "_Project", "Scripts", "Scripts", "GameController.cs");
            Assert.IsTrue(File.Exists(source), $"Expected GameController at {source}");
            var text = File.ReadAllText(source);

            int localIndex = text.IndexOf("private void ExecuteStackMove(", System.StringComparison.Ordinal);
            int networkIndex = text.IndexOf("private void ExecuteStackMoveNetwork(", System.StringComparison.Ordinal);
            Assert.Greater(localIndex, -1, "Local execution path not found");
            Assert.Greater(networkIndex, -1, "Network execution path not found");

            var localBody = text.Substring(localIndex, networkIndex - localIndex);
            var networkBody = text.Substring(networkIndex);

            AssertEndpointPrecedesBreak(localBody, "hopOrigin = hopTarget;", "Local");
            AssertEndpointPrecedesBreak(localBody, "successfulHops = hop + 1;", "Local");
            AssertEndpointPrecedesBreak(networkBody, "lastReachedHop = hopTarget;", "Network");
            AssertEndpointPrecedesBreak(networkBody, "successfulHops = hop + 1;", "Network");
        }

        private static void AssertEndpointPrecedesBreak(string body, string assignment, string label)
        {
            int guardIndex = body.IndexOf("landedLight + landedDark == 0", System.StringComparison.Ordinal);
            int assignIndex = body.IndexOf(assignment, System.StringComparison.Ordinal);

            Assert.Greater(guardIndex, -1, $"{label}: landed guard not found");
            Assert.Greater(assignIndex, -1, $"{label}: expected '{assignment}'");
            Assert.Less(assignIndex, guardIndex,
                $"{label}: '{assignment}' must precede the clash-only break, " +
                "otherwise a clash-only hop reports and animates the wrong destination");
        }
    }
}
