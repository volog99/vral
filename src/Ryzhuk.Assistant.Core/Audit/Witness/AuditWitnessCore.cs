using System.Security.Cryptography;
using NSec.Cryptography;

namespace Ryzhuk.Assistant.Core.Audit.Witness;

/// <summary>
/// The pure witness logic (AUDITANCHOR2B, spec 5.2): add-checkpoint and status over a per-SID state behind <see cref="IAuditWitnessStore"/>.
/// It will run inside the elevated Broker, so every input is hostile: it never throws for bad input, it answers with a fixed code. The witness
/// never accepts a lower seq, and it answers <c>ok</c> only after the compare-and-swap replace succeeded, with a cosignature (AUDITANCHOR2C)
/// of the state just persisted. The witness private key is a constructor input only: it is never stored in the state, returned or logged.
/// </summary>
public sealed class AuditWitnessCore(IAuditWitnessStore store, TimeProvider clock, Key witnessKey, string witnessName)
{
    /// <summary>The longest proof (rows between <c>old</c> and the new seq) accepted in one call.</summary>
    public const int MaxProofRows = 256;

    private static readonly AuditWitnessResult NotEnrolledResult = new(AuditWitnessCodes.NotEnrolled);
    private static readonly AuditWitnessResult UnavailableResult = new(AuditWitnessCodes.Unavailable);

    private readonly byte[] _witnessPublicKey = witnessKey.PublicKey.Export(KeyBlobFormat.RawPublicKey);

    public AuditWitnessResult AddCheckpoint(string sid, long old, string noteText, IReadOnlyList<(long Seq, string MacHex)> proof)
    {
        if (string.IsNullOrEmpty(sid))
        {
            return NotEnrolledResult;
        }

        AuditWitnessState? state;
        try
        {
            state = store.Read(sid);
        }
        catch (Exception)
        {
            return UnavailableResult;
        }

        if (state is null)
        {
            return NotEnrolledResult;
        }

        if (!TryVerifyEnrolled(state, noteText, out var checkpoint))
        {
            return new AuditWitnessResult(AuditWitnessCodes.BadSignature);
        }

        if (old < 0 || old > checkpoint.Seq || proof is null || proof.Count > MaxProofRows)
        {
            return new AuditWitnessResult(AuditWitnessCodes.BadRequest);
        }

        if (old != state.Seq)
        {
            return Persist(sid, state, state with { Conflicts = state.Conflicts + 1, Version = state.Version + 1 }, AuditWitnessCodes.Conflict);
        }

        if (!TryRecompute(state.Head, old, checkpoint.Seq, proof, out var recomputed))
        {
            return new AuditWitnessResult(AuditWitnessCodes.BadProof);
        }

        if (checkpoint.Seq == old)
        {
            if (!CryptographicOperations.FixedTimeEquals(checkpoint.Head, state.Head))
            {
                var firstFork = state.FirstFork ?? new AuditWitnessFork(checkpoint.Seq, checkpoint.Head);
                return Persist(sid, state, state with { Forks = state.Forks + 1, FirstFork = firstFork, Version = state.Version + 1 }, AuditWitnessCodes.Fork);
            }
        }
        else if (!CryptographicOperations.FixedTimeEquals(recomputed, checkpoint.Head))
        {
            return new AuditWitnessResult(AuditWitnessCodes.BadProof);
        }

        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        string cosignature;
        try
        {
            cosignature = AuditCosignature.Sign(witnessKey, witnessName, now, state.Origin, checkpoint.Seq, recomputed);
        }
        catch (Exception ex) when (ex is ArgumentException or ObjectDisposedException or CryptographicException)
        {
            // A witness key or name the format refuses, a disposed or broken key, or a clock before 1970 must not accept anything.
            return UnavailableResult;
        }

        var accepted = state with
        {
            Seq = checkpoint.Seq,
            Head = recomputed,
            Version = state.Version + 1,
            LastAcceptedUnixSeconds = now,
            HasAcceptedUnderOrigin = true,
            LastCosignature = cosignature,
        };
        return Persist(sid, state, accepted, AuditWitnessCodes.Ok);
    }

    public AuditWitnessStatusResult Status(string sid)
    {
        if (string.IsNullOrEmpty(sid))
        {
            return new AuditWitnessStatusResult(AuditWitnessCodes.NotEnrolled);
        }

        try
        {
            var s = store.Read(sid);
            return s is null
                ? new AuditWitnessStatusResult(AuditWitnessCodes.NotEnrolled)
                : new AuditWitnessStatusResult(AuditWitnessCodes.Ok, new AuditWitnessSnapshot(
                    s.Origin, s.Seq, (byte[])s.Head.Clone(), s.LastAcceptedUnixSeconds, s.HasAcceptedUnderOrigin, s.Conflicts, s.Forks, s.FirstFork,
                    s.LastCosignature, (byte[])_witnessPublicKey.Clone()));
        }
        catch (Exception)
        {
            return new AuditWitnessStatusResult(AuditWitnessCodes.Unavailable);
        }
    }

    /// <summary>Replaces the state (compare-and-swap) and only then answers <paramref name="code"/>; a lost swap is a conflict with the fresh state.</summary>
    private AuditWitnessResult Persist(string sid, AuditWitnessState current, AuditWitnessState next, string code)
    {
        try
        {
            if (store.TryReplace(sid, current.Version, next))
            {
                return new AuditWitnessResult(code, next.Seq, (byte[])next.Head.Clone(),
                    code == AuditWitnessCodes.Ok ? next.LastCosignature : null);
            }

            var fresh = store.Read(sid);
            return fresh is null
                ? NotEnrolledResult
                : new AuditWitnessResult(AuditWitnessCodes.Conflict, fresh.Seq, (byte[])fresh.Head.Clone());
        }
        catch (Exception)
        {
            return UnavailableResult;
        }
    }

    private static bool TryVerifyEnrolled(AuditWitnessState state, string noteText, out (string Origin, long Seq, byte[] Head) checkpoint)
    {
        checkpoint = default;
        try
        {
            var key = PublicKey.Import(SignatureAlgorithm.Ed25519, state.PublicKey, KeyBlobFormat.RawPublicKey);
            return AuditCheckpointNote.TryVerify(key, state.KeyName, noteText, out checkpoint)
                && string.Equals(checkpoint.Origin, state.Origin, StringComparison.Ordinal);
        }
        catch (Exception)
        {
            // A corrupt enrolled key must not accept anything.
            return false;
        }
    }

    /// <summary>The head after the proof rows; false for a wrong length, a non-contiguous seq or a mac the chain refuses.</summary>
    private static bool TryRecompute(byte[] head, long old, long seq, IReadOnlyList<(long Seq, string MacHex)> proof, out byte[] recomputed)
    {
        recomputed = head;
        if (proof.Count != seq - old)
        {
            return false;
        }

        try
        {
            for (var i = 0; i < proof.Count; i++)
            {
                if (proof[i].Seq != old + 1 + i)
                {
                    return false;
                }

                recomputed = AuditChainHead.Next(recomputed, proof[i].Seq, proof[i].MacHex);
            }

            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
