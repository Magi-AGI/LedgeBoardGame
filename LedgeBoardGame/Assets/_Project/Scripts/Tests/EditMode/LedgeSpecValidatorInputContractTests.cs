using System;
using NUnit.Framework;
using Magi.LedgeBoardGame.Models.Spec;

namespace Magi.LedgeBoardGame.Tests.EditMode
{
    /// Input-boundary contract for LedgeSpecValidator (F5).
    ///
    /// LedgeGameSpecLoader deserializes with MissingMemberHandling.Ignore and
    /// LedgeGameSpec has no default initializers, so a syntactically valid but
    /// structurally incomplete payload — "{}", a config with no board, a board
    /// with no rings — produces a spec whose sections are null. The validator
    /// used to dereference spec.Config.Board immediately after its top-level
    /// null guard, so those inputs raised NullReferenceException.
    ///
    /// That mattered because of where callers put their try/catch:
    /// LedgeGameModule.TryLoadRuntimeConfig wraps only LoadFromJson and calls
    /// Validate *outside* the catch, so an incomplete spec escaped as an NRE
    /// instead of the InvalidOperationException every other rejected-spec case
    /// in the validator raises.
    ///
    /// These tests assert only the failure *contract* — rejected with
    /// InvalidOperationException, naming the missing section. They deliberately
    /// assert nothing about spec authority or which fields a spec ought to
    /// contain; that architecture question is unresolved and out of scope.
    [TestFixture]
    public class LedgeSpecValidatorInputContractTests
    {
        private static Exception Capture(string json)
        {
            var spec = LedgeGameSpecLoader.LoadFromJson(json);
            Assert.IsNotNull(spec, $"Loader should still deserialize {json} into an object");
            return Assert.Catch(() => LedgeSpecValidator.Validate(spec));
        }

        /// A spec whose config/board/rings are structurally PRESENT, so
        /// ValidateStructure gets past them and reaches the phases/moves
        /// guards. Content correctness is irrelevant here: ValidateStructure
        /// runs in full before ValidateBoardConfig, so these tests reach the
        /// section they target without having to spell out a legal 49-space
        /// board. `extraSections` is appended as raw JSON members.
        private static string ValidBoardOnlySpec(string extraSections = null)
        {
            const string board =
                "\"config\":{\"board\":{\"spaces\":49,\"rings\":[{\"name\":\"center\",\"spaceIds\":[0]}]}}";
            return string.IsNullOrEmpty(extraSections)
                ? "{" + board + "}"
                : "{" + board + "," + extraSections + "}";
        }

        /// The premise: empty JSON really does deserialize to all-null sections
        /// rather than being saved by default initializers. If LedgeGameSpec
        /// ever gains defaults, this test fails and the rest of the fixture
        /// should be revisited rather than silently asserting a dead contract.
        [Test]
        public void EmptyJson_DeserializesWithNullSections()
        {
            var spec = LedgeGameSpecLoader.LoadFromJson("{}");

            Assert.IsNotNull(spec, "Newtonsoft returns an instance for {}");
            Assert.IsNull(spec.Config, "Config has no default initializer");
            Assert.IsNull(spec.Phases, "Phases has no default initializer");
            Assert.IsNull(spec.Moves, "Moves has no default initializer");
        }

        [Test]
        public void Validate_NullSpec_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => LedgeSpecValidator.Validate(null));
        }

        [Test]
        public void Validate_EmptyJsonSpec_ThrowsInvalidOperationNotNullReference()
        {
            var ex = Capture("{}");

            Assert.IsInstanceOf<InvalidOperationException>(ex,
                "An incomplete spec is a validation failure, not a NullReferenceException");
            Assert.That(ex.Message, Does.Contain("config"),
                "The message should name the missing section");
        }

        [Test]
        public void Validate_MissingBoard_ThrowsInvalidOperationNamingBoard()
        {
            var ex = Capture("{\"config\":{\"minPlayers\":2,\"maxPlayers\":8}}");

            Assert.IsInstanceOf<InvalidOperationException>(ex);
            Assert.That(ex.Message, Does.Contain("config.board"));
        }

        [Test]
        public void Validate_MissingRings_ThrowsInvalidOperationNamingRings()
        {
            // Spaces is correct here, so this reaches past the spaces check and
            // would previously have NRE'd on the null Rings enumeration.
            var ex = Capture("{\"config\":{\"board\":{\"spaces\":49}}}");

            Assert.IsInstanceOf<InvalidOperationException>(ex);
            Assert.That(ex.Message, Does.Contain("rings"));
        }

        [Test]
        public void Validate_RingMissingSpaceIds_ThrowsInvalidOperationNamingSpaceIds()
        {
            var ex = Capture(
                "{\"config\":{\"board\":{\"spaces\":49,\"rings\":[{\"name\":\"center\"}]}}}");

            Assert.IsInstanceOf<InvalidOperationException>(ex);
            Assert.That(ex.Message, Does.Contain("spaceIds"));
        }

        [Test]
        public void Validate_RingMissingName_ThrowsInvalidOperationNamingName()
        {
            var ex = Capture(
                "{\"config\":{\"board\":{\"spaces\":49,\"rings\":[{\"spaceIds\":[0]}]}}}");

            Assert.IsInstanceOf<InvalidOperationException>(ex);
            Assert.That(ex.Message, Does.Contain("name"));
        }

        [Test]
        public void Validate_NullRingEntry_ThrowsInvalidOperation()
        {
            var ex = Capture(
                "{\"config\":{\"board\":{\"spaces\":49,\"rings\":[null]}}}");

            Assert.IsInstanceOf<InvalidOperationException>(ex);
        }

        /// Deeply nested emptiness must not reach the board-content checks as
        /// a dereference either. Pinned to the structural message: with only
        /// `InvalidOperationException` asserted this passed in the RED run too,
        /// because the old code failed on `spaces != 49` before reaching rings.
        [Test]
        public void Validate_EmptyNestedObjects_ThrowsInvalidOperation()
        {
            var ex = Capture("{\"config\":{\"board\":{}}}");

            Assert.IsInstanceOf<InvalidOperationException>(ex,
                "A board object with no fields is a validation failure");
            Assert.That(ex.Message, Does.Contain("rings"),
                "Must fail on the missing structural section, not the space count");
        }

        /// The structural guards for phases/moves need a spec that is otherwise
        /// complete, otherwise the missing config/board/rings checks fire first
        /// and these branches are never reached.
        [Test]
        public void Validate_MissingPhases_ThrowsInvalidOperationNamingPhases()
        {
            var ex = Capture(ValidBoardOnlySpec());

            Assert.IsInstanceOf<InvalidOperationException>(ex);
            Assert.That(ex.Message, Does.Contain("phases"));
        }

        [Test]
        public void Validate_NullPhaseEntry_ThrowsInvalidOperationNamingPhases()
        {
            var ex = Capture(ValidBoardOnlySpec("\"phases\":[null],\"moves\":{}"));

            Assert.IsInstanceOf<InvalidOperationException>(ex);
            Assert.That(ex.Message, Does.Contain("phases"));
        }

        [Test]
        public void Validate_MissingMoves_ThrowsInvalidOperationNamingMoves()
        {
            var ex = Capture(ValidBoardOnlySpec(
                "\"phases\":[{\"name\":\"placement\"}]"));

            Assert.IsInstanceOf<InvalidOperationException>(ex);
            Assert.That(ex.Message, Does.Contain("moves"));
        }

        /// Structural guards must not mask the pre-existing content checks:
        /// a structurally complete spec with the wrong space count still has to
        /// fail for the original reason.
        [Test]
        public void Validate_StructurallyCompleteButWrongSpaces_StillFailsOnSpaceCount()
        {
            var ex = Capture(
                "{\"config\":{\"board\":{\"spaces\":7,\"rings\":[{\"name\":\"center\",\"spaceIds\":[0]}]}}," +
                "\"phases\":[],\"moves\":{}}");

            Assert.IsInstanceOf<InvalidOperationException>(ex);
            Assert.That(ex.Message, Does.Contain("49"),
                "The original space-count contract must still be the reported failure");
        }

        /// Whole-pipeline shape: the loader returns null for empty input and
        /// the validator rejects that with ArgumentNullException, so no caller
        /// can reach the content checks with nothing at all.
        [Test]
        public void LoadFromJson_EmptyString_ReturnsNullAndValidateRejectsIt()
        {
            Assert.IsNull(LedgeGameSpecLoader.LoadFromJson(""));
            Assert.Throws<ArgumentNullException>(
                () => LedgeSpecValidator.Validate(LedgeGameSpecLoader.LoadFromJson("")));
        }
    }
}
