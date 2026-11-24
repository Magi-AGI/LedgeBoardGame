using System;
using System.Collections.Generic;
using System.Linq;
using Magi.LedgeBoardGame.Builder;

namespace Magi.LedgeBoardGame.Models.Spec
{
    public static class LedgeSpecValidator
    {
        public static void Validate(LedgeGameSpec spec)
        {
            if (spec == null)
            {
                throw new ArgumentNullException(nameof(spec));
            }

            ValidateStructure(spec);
            ValidateBoardConfig(spec);
            ValidateColors(spec);
            ValidatePhasesAndMoves(spec);
        }

        /// Structural presence checks for the object graph the rest of this
        /// validator dereferences. The loader runs with
        /// MissingMemberHandling.Ignore, so a syntactically valid but
        /// incomplete payload (`{}`, a config with no board, a board with no
        /// rings) deserializes into a LedgeGameSpec whose sections are null.
        /// Without these guards the first dereference threw
        /// NullReferenceException, which escaped the callers' expectations:
        /// LedgeGameModule.TryLoadRuntimeConfig wraps only the *parse* in a
        /// try/catch and calls Validate outside it, so an incomplete spec
        /// surfaced as an NRE instead of the InvalidOperationException every
        /// other failed spec expectation in this file raises.
        ///
        /// These checks assert nothing new about the spec's content — they only
        /// make "this section is absent" report as a validation failure with
        /// the same exception type and a message naming the missing section.
        private static void ValidateStructure(LedgeGameSpec spec)
        {
            if (spec.Config == null)
            {
                throw new InvalidOperationException("Spec is missing its 'config' section.");
            }

            if (spec.Config.Board == null)
            {
                throw new InvalidOperationException("Spec is missing 'config.board'.");
            }

            if (spec.Config.Board.Rings == null)
            {
                throw new InvalidOperationException("Spec is missing 'config.board.rings'.");
            }

            for (int i = 0; i < spec.Config.Board.Rings.Count; i++)
            {
                var ring = spec.Config.Board.Rings[i];
                if (ring == null)
                {
                    throw new InvalidOperationException($"Spec ring at index {i} is null.");
                }

                if (string.IsNullOrEmpty(ring.Name))
                {
                    throw new InvalidOperationException($"Spec ring at index {i} is missing its 'name'.");
                }

                if (ring.SpaceIds == null)
                {
                    throw new InvalidOperationException($"Spec ring '{ring.Name}' is missing 'spaceIds'.");
                }
            }

            if (spec.Phases == null)
            {
                throw new InvalidOperationException("Spec is missing its 'phases' section.");
            }

            if (spec.Phases.Any(p => p == null))
            {
                throw new InvalidOperationException("Spec 'phases' contains a null entry.");
            }

            if (spec.Moves == null)
            {
                throw new InvalidOperationException("Spec is missing its 'moves' section.");
            }
        }

        private static void ValidateBoardConfig(LedgeGameSpec spec)
        {
            var boardConfig = spec.Config.Board;
            if (boardConfig.Spaces != 49)
            {
                throw new InvalidOperationException($"Spec board spaces should be 49 but was {boardConfig.Spaces}.");
            }

            var builder = BoardGraphBuilder.CreateHexagonalBoard();
            var board = builder.BuildBoard(0, 0);

            if (board.SpaceMetadata.Count != 49)
            {
                throw new InvalidOperationException($"BoardGraphBuilder produced {board.SpaceMetadata.Count} spaces instead of 49.");
            }

            var specIds = new HashSet<int>();
            foreach (var ring in boardConfig.Rings)
            {
                foreach (var id in ring.SpaceIds)
                {
                    specIds.Add(id);
                    if (!board.SpaceMetadata.ContainsKey(id))
                    {
                        throw new InvalidOperationException($"Spec references space {id} in ring '{ring.Name}' that does not exist in BoardGraphBuilder.");
                    }

                    var meta = board.SpaceMetadata[id];
                    var expectedRingIndex = ring.Name switch
                    {
                        "center" => 0,
                        "inner" => 1,
                        "innerMiddle" => 2,
                        "outerMiddle" => 3,
                        "outer" => 4,
                        _ => throw new InvalidOperationException($"Unexpected ring name '{ring.Name}' in spec.")
                    };

                    // Color-labeled ring3 vertices appear in both the "outerMiddle" ring (ringIndex 3)
                    // and the "outer" ring (expected ringIndex 4) of the spec; tolerate that overlap.
                    var ringIndexMatches = meta.RingIndex == expectedRingIndex ||
                                           (!string.IsNullOrEmpty(meta.ColorLabel) && ring.Name == "outer" && meta.RingIndex == 3);

                    if (!ringIndexMatches)
                    {
                        throw new InvalidOperationException(
                            $"Space {id} in ring '{ring.Name}' has ringIndex {meta.RingIndex} but expected {expectedRingIndex}.");
                    }
                }
            }

            var expectedIds = new HashSet<int>(Enumerable.Range(0, 49));
            if (!expectedIds.SetEquals(specIds))
            {
                throw new InvalidOperationException("Spec rings do not collectively cover exactly spaces 0-48.");
            }
        }

        private static void ValidateColors(LedgeGameSpec spec)
        {
            var colors = spec.Config.Board.LedgeColors;
            if (colors == null || colors.Count != LedgeConfigConstants.LedgeColors.Count)
            {
                throw new InvalidOperationException("Spec ledgeColors length does not match code constants.");
            }

            if (!colors.SequenceEqual(LedgeConfigConstants.LedgeColors))
            {
                throw new InvalidOperationException("Spec ledgeColors sequence does not match code constants.");
            }
        }

        private static void ValidatePhasesAndMoves(LedgeGameSpec spec)
        {
            var phaseNames = spec.Phases.Select(p => p.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var expectedPhases = new[] { "placement", "movement" };
            if (!phaseNames.SequenceEqual(expectedPhases.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("Spec phases must be exactly 'placement' and 'movement'.");
            }

            var moveNames = spec.Moves.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var expectedMoves = new[] { "placeToken", "moveToken", "endTurn" };
            if (!moveNames.SequenceEqual(expectedMoves.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("Spec moves must be exactly placeToken, moveToken, and endTurn.");
            }
        }
    }
}
