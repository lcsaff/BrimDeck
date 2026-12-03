using System.Text.Json.Nodes;
using BrimDeck.PluginSdk;

namespace BrimDeck.PluginHost;

public sealed partial class ExternalPackageStore
{
    internal IReadOnlyList<ExternalPackageRecord> Transactions => _index.Values.ToArray();
    internal void Checkpoint(string phase) => _checkpoint?.Invoke(phase);
    internal string CandidateDirectory(ExternalPackageRecord candidate)
    {
        if (candidate.Stage is not { Length: 32 } stage || !Guid.TryParseExact(stage, "N", out _)) throw new InvalidDataException("Invalid staging path.");
        string path = Path.Combine(_root, "staging", stage), target = VersionDirectory(candidate);
        CheckPath(target);
        if (Directory.Exists(path))
        {
            VerifyDirectory(candidate, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (Directory.Exists(target)) { VerifyDirectory(candidate, target); Delete(path); }
            else Directory.Move(path, target);
        }
        VerifyDirectory(candidate, target); return target;
    }
    internal ExternalPackageRecord BeginUpdate(string archive, string digest, JsonNode? settings, JsonNode? credentials)
    {
        lock (_gate)
        {
            var package = ReadVerified(archive, digest); ValidateOwnership(package.Manifest);
            var previous = Require(package.Manifest.Id);
            if (previous.Pending is not null) throw new PluginException("operation-pending", "Recover the previous operation first.");
            if (Version.Parse(package.Manifest.Version) <= Version.Parse(previous.Manifest.Version))
                throw new PluginException("version-content-conflict", "An update must increase the package version.");
            var candidate = Stage(package, archive) with
            {
                Enabled = previous.Enabled, Previous = previous, PreviousSettings = settings?.DeepClone(), PreviousCredentials = credentials?.DeepClone(),
                Pending = "update-staged"
            };
            Save(package.Manifest.Id, candidate); Checkpoint("update-staged"); return candidate;
        }
    }
    internal ExternalPackageRecord MarkValidated(string id, JsonNode? settings, JsonNode? credentials)
    {
        lock (_gate)
        {
            var record = Require(id) with { Pending = "candidate-validated", CandidateSettings = settings?.DeepClone(), CandidateCredentials = credentials?.DeepClone() };
            Save(id, record); Checkpoint("candidate-validated"); return record;
        }
    }
    internal ExternalPackageRecord CommitUpdate(string id)
    {
        lock (_gate)
        {
            var record = Require(id);
            // Place the immutable candidate before launching it. Windows cannot rename
            // a process working directory while that process is running.
            CandidateDirectory(record);
            Save(id, record with { Pending = "update-committed", Stage = null });
            Checkpoint("update-committed"); return _index[id];
        }
    }
    internal void CompleteUpdate(string id, bool keepPrevious)
    {
        lock (_gate)
        {
            var record = Require(id);
            if (!keepPrevious && record.Previous is { } previous) Delete(VersionDirectory(previous));
            Save(id, record with
            {
                Pending = null, Stage = null, Previous = keepPrevious ? record.Previous : null,
                PreviousSettings = keepPrevious ? record.PreviousSettings : null,
                PreviousCredentials = keepPrevious ? record.PreviousCredentials : null,
                CandidateSettings = null, CandidateCredentials = null
            });
        }
    }
    internal void MarkActivationCommitted(string id, JsonNode? settings, JsonNode? credentials)
    {
        lock (_gate) Save(id, Require(id) with { Enabled = true, Pending = "update-committed", CandidateSettings = settings?.DeepClone(), CandidateCredentials = credentials?.DeepClone() });
    }
    internal ExternalPackageRecord RollbackUpdate(string id)
    {
        lock (_gate)
        {
            var record = Require(id); var previous = record.Previous ?? throw new InvalidDataException("Missing rollback record.");
            VerifyDirectory(previous);
            // Restore the journal before cleanup: a cleanup interruption cannot lose the old selection.
            Save(id, previous);
            if (record.Stage is { Length: 32 } stage && Guid.TryParseExact(stage, "N", out _)) Delete(Path.Combine(_root, "staging", stage));
            Delete(VersionDirectory(record)); return previous;
        }
    }
}
