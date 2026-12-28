namespace Dokimos.Core

open System
open System.IO
open System.Runtime.InteropServices

/// A named, immutable baseline acceptance. A newer acceptance supersedes an
/// older one for the same name; neither is ever rewritten.
type BaselineAcceptance =
    { Name: string
      SnapshotId: string
      AcceptedAt: DateTimeOffset
      Actor: string
      Reason: string }

type PutOutcome =
    | Stored
    | AlreadyStored

/// Expected store outcomes are values. Only unexpected I/O escapes as an
/// exception and is handled at the operational fault boundary.
type StoreError =
    | IdentityConflict of snapshotId: string
    | IdentityMismatch of claimed: string * derived: string
    | SnapshotNotFound of snapshotId: string
    | InvalidStoredEvidence of location: string * reason: string
    | StoreNotInitialized of location: string

/// Storage boundary for longitudinal evidence. Comparison, evaluation and
/// history depend only on this record, so filesystem, Git, object storage or
/// a service can back it without changing domain logic.
type EvidenceStore =
    { Describe: string
      Put: CanonicalSnapshot -> Result<PutOutcome, StoreError>
      TryGet: string -> Result<CanonicalSnapshot option, StoreError>
      List: unit -> Result<CanonicalSnapshot list, StoreError>
      Accept: BaselineAcceptance -> Result<PutOutcome, StoreError>
      Acceptances: string -> Result<BaselineAcceptance list, StoreError>
      /// Publishes one `dokimos.evidence-provenance/1` record. Passing and
      /// failing runs are published the same way and independently; each is
      /// immutable under its EvidenceId.
      PutProvenance: EvidenceReuse.PriorEvidence -> Result<PutOutcome, StoreError>
      /// Every published record for one test, passing or failing.
      Provenance: string -> Result<EvidenceReuse.PriorEvidence list, StoreError> }

module EvidenceStore =
    /// Schema-2.0.0 identities are derived from content; a claimed identity
    /// that does not match its content is rejected. Schema-1.0.0 evidence
    /// predates derived identity and is stored under its recorded id.
    let verifyIdentity (snapshot: CanonicalSnapshot) =
        if snapshot.SchemaVersion = "1.0.0" then Ok snapshot
        else
            let derived = CanonicalSnapshot.identity snapshot.Repository snapshot.Revision (Contracts.evidenceDigest snapshot)
            if derived = snapshot.SnapshotId then Ok snapshot else Error(IdentityMismatch(snapshot.SnapshotId, derived))

    let currentBaseline (store: EvidenceStore) name =
        store.Acceptances name
        |> Result.bind (fun acceptances ->
            match acceptances |> List.sortBy _.AcceptedAt |> List.tryLast with
            | None -> Ok None
            | Some acceptance ->
                store.TryGet acceptance.SnapshotId
                |> Result.bind (function
                    | Some snapshot -> Ok(Some(acceptance, snapshot))
                    | None -> Error(SnapshotNotFound acceptance.SnapshotId)))

    let describeError =
        function
        | IdentityConflict id -> "store-identity-conflict", $"A different snapshot is already stored as {id}; stored evidence is immutable."
        | IdentityMismatch (claimed, derived) -> "store-identity-mismatch", $"Evidence claims identity {claimed} but its content derives {derived}."
        | SnapshotNotFound id -> "snapshot-not-found", $"No snapshot {id} exists in the store."
        | InvalidStoredEvidence (location, reason) -> "store-invalid-evidence", $"{location}: {reason}"
        | StoreNotInitialized location -> "store-not-initialized", $"{location} is not a Dokimos evidence store; run `dokimos store init --store {location}`."

    let exitCode =
        function
        | IdentityConflict _
        | IdentityMismatch _ -> ExitCodes.StoreConflict
        | SnapshotNotFound _
        | InvalidStoredEvidence _
        | StoreNotInitialized _ -> ExitCodes.EvidenceUnavailable

/// A directory-backed store. With the directory checked out from a dedicated
/// evidence branch (`dokimos-evidence`), it is the Git-backed store: Dokimos
/// writes immutable files, and the integration commits and pushes them.
///
/// Layout (store schema 1.1.0; 1.1.0 only adds `provenance/`, so a 1.0.0
/// store opens unchanged and gains the directory on its first record):
///   dokimos-store.json                       store marker
///   snapshots/<sha256(id)[0..24]>.json       one immutable file per snapshot
///   baselines/<name>/<acceptedAt>.json       immutable acceptance records
///   provenance/<sha256(test-id)[0..24]>/<sha256(evidence-id)[0..24]>.json
///                                            immutable dokimos.evidence-provenance/1
///                                            records, passing and failing alike
module FileSystemStore =
    [<Literal>]
    let MarkerFile = "dokimos-store.json"

    [<Literal>]
    let StoreSchemaVersion = "1.1.0"

    let marker =
        Contracts.serialize
            {| Contract = "dokimos.store"
               SchemaVersion = StoreSchemaVersion
               Layout =
                "snapshots/<sha256(snapshot-id)[0..24]>.json; baselines/<name>/<accepted-at>.json; provenance/<sha256(test-id)[0..24]>/<sha256(evidence-id)[0..24]>.json"
               Immutability = "Files are created once and never replaced. A different snapshot or provenance record under an existing identity is rejected." |}

    let private snapshotFile root (id: string) =
        Path.Combine(root, "snapshots", (Contracts.sha256 id).Substring(0, 24) + ".json")

    let private provenanceDirectory root (testId: string) =
        Path.Combine(root, "provenance", (Contracts.sha256 testId).Substring(0, 24))

    let private provenanceFile root (record: EvidenceReuse.PriorEvidence) =
        Path.Combine(provenanceDirectory root record.TestId, (Contracts.sha256 record.EvidenceId).Substring(0, 24) + ".json")

    let private safeName (name: string) =
        if String.IsNullOrWhiteSpace name || name |> Seq.exists (fun c -> not (Char.IsLetterOrDigit c || c = '-' || c = '_')) then
            Error(InvalidStoredEvidence(name, "baseline names may contain only letters, digits, '-' and '_'"))
        else Ok name

    let private writeDurably (path: string) (content: string) =
        use stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write)
        stream.Write(ReadOnlySpan(Text.Encoding.UTF8.GetBytes content))
        stream.Flush true

    let private discard (path: string) =
        try File.Delete path
        with
        | :? IOException
        | :? UnauthorizedAccessException -> () // a leftover *.tmp file is never read as evidence

    [<DllImport("libc")>]
    extern int private link(string existing, string created)

    /// Gives a file its final name unless that name is taken. Outside Windows
    /// File.Move checks and then renames, which could replace a concurrent
    /// writer's file; a hard link cannot. File systems without hard links use
    /// File.Move.
    let private moveNew (temporary: string) (path: string) =
        if not (OperatingSystem.IsWindows()) && link (temporary, path) = 0 then true
        else
            try
                File.Move(temporary, path)
                true
            with :? IOException when File.Exists path ->
                false

    /// Creates a file only if it does not exist. Returns false when it does.
    /// The content is written to a temporary file and moved into place without
    /// replacing, so an interrupted write never holds the final name, and a
    /// failed write escapes as the I/O error it is.
    let private createNew (path: string) (content: string) =
        match Path.GetDirectoryName path with
        | null -> ()
        | directory -> Directory.CreateDirectory directory |> ignore
        if File.Exists path then false
        else
            let temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp"
            try
                writeDurably temporary content
                moveNew temporary path
            finally
                discard temporary

    let init root =
        Directory.CreateDirectory(Path.Combine(root, "snapshots")) |> ignore
        Directory.CreateDirectory(Path.Combine(root, "baselines")) |> ignore
        createNew (Path.Combine(root, MarkerFile)) marker |> ignore

    let private readSnapshotFile path =
        Contracts.readSnapshot (File.ReadAllText path)
        |> Result.mapError (fun reason -> InvalidStoredEvidence(path, reason))

    let private acceptanceJson (a: BaselineAcceptance) =
        Contracts.serialize
            {| Contract = "dokimos.baseline-acceptance"
               SchemaVersion = "1.0.0"
               Name = a.Name
               SnapshotId = a.SnapshotId
               AcceptedAt = a.AcceptedAt
               Actor = a.Actor
               Reason = a.Reason |}

    let private readAcceptance path =
        let decoder: Json.Decoder<BaselineAcceptance> =
            fun e ->
                Json.result {
                    let! schema = Json.field "SchemaVersion" Json.string e
                    do! if schema = "1.0.0" then Ok() else Error("unsupported-acceptance-schema:" + schema)
                    let! name = Json.field "Name" Json.nonEmptyString e
                    let! id = Json.field "SnapshotId" Json.nonEmptyString e
                    let! at = Json.field "AcceptedAt" Json.dateTimeOffset e
                    let! actor = Json.field "Actor" Json.string e
                    let! reason = Json.field "Reason" Json.string e
                    return { Name = name; SnapshotId = id; AcceptedAt = at; Actor = actor; Reason = reason }
                }
        Json.parse decoder (File.ReadAllText path)
        |> Result.mapError (fun e -> InvalidStoredEvidence(path, string e))

    /// A stored record is read back strictly: it must parse, be complete and
    /// self-consistent, and belong to the test whose directory holds it.
    let private readProvenanceFile (testId: string) path : Result<EvidenceReuse.PriorEvidence, StoreError> =
        Json.parse EvidenceReuseWire.provenanceRecord (File.ReadAllText path)
        |> Result.mapError (fun e -> InvalidStoredEvidence(path, string e))
        |> Result.bind (fun record ->
            if record.TestId <> testId then Error(InvalidStoredEvidence(path, $"record for test '{record.TestId}' is filed under '{testId}'"))
            else
                match EvidenceReuse.recordProblem record with
                | None -> Ok record
                | Some(EvidenceReuse.RecordIncomplete reason) -> Error(InvalidStoredEvidence(path, reason))
                | Some(EvidenceReuse.RecordIdentityNotDerived(claimed, derived)) -> Error(IdentityMismatch(claimed, derived)))

    let private sequence results =
        List.foldBack (fun item state -> Result.bind (fun values -> Result.map (fun v -> v :: values) item) state) results (Ok [])

    let openStore (root: string) : Result<EvidenceStore, StoreError> =
        if not (File.Exists(Path.Combine(root, MarkerFile))) then Error(StoreNotInitialized root)
        else
            let tryGet id =
                let path = snapshotFile root id
                if File.Exists path then readSnapshotFile path |> Result.map Some else Ok None

            let put (snapshot: CanonicalSnapshot) =
                EvidenceStore.verifyIdentity snapshot
                |> Result.bind (fun snapshot ->
                    let json = Contracts.serialize (Contracts.snapshotDto snapshot)
                    if createNew (snapshotFile root snapshot.SnapshotId) json then Ok Stored
                    else
                        tryGet snapshot.SnapshotId
                        |> Result.bind (function
                            | Some existing when Contracts.evidenceDigest existing = Contracts.evidenceDigest snapshot -> Ok AlreadyStored
                            | _ -> Error(IdentityConflict snapshot.SnapshotId)))

            let list () =
                let dir = Path.Combine(root, "snapshots")
                if not (Directory.Exists dir) then Ok []
                else Directory.EnumerateFiles(dir, "*.json") |> Seq.sort |> Seq.map readSnapshotFile |> Seq.toList |> sequence

            let acceptances name =
                safeName name
                |> Result.bind (fun name ->
                    let dir = Path.Combine(root, "baselines", name)
                    if not (Directory.Exists dir) then Ok []
                    else Directory.EnumerateFiles(dir, "*.json") |> Seq.sort |> Seq.map readAcceptance |> Seq.toList |> sequence)

            let accept (acceptance: BaselineAcceptance) =
                safeName acceptance.Name
                |> Result.bind (fun name ->
                    tryGet acceptance.SnapshotId
                    |> Result.bind (function
                        | None -> Error(SnapshotNotFound acceptance.SnapshotId)
                        | Some _ ->
                            let stamp = acceptance.AcceptedAt.UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff'Z'")
                            let path = Path.Combine(root, "baselines", name, stamp + ".json")
                            if createNew path (acceptanceJson acceptance) then Ok Stored
                            else
                                readAcceptance path
                                |> Result.bind (fun existing ->
                                    if existing = acceptance then Ok AlreadyStored
                                    else Error(IdentityConflict(name + "@" + stamp)))))

            let putProvenance (record: EvidenceReuse.PriorEvidence) =
                match EvidenceReuse.recordProblem record with
                | Some(EvidenceReuse.RecordIncomplete reason) -> Error(InvalidStoredEvidence(record.EvidenceId, reason))
                | Some(EvidenceReuse.RecordIdentityNotDerived(claimed, derived)) -> Error(IdentityMismatch(claimed, derived))
                | None ->
                    let path = provenanceFile root record
                    if createNew path (Contracts.serialize (EvidenceReuseWire.recordWire record)) then Ok Stored
                    else
                        readProvenanceFile record.TestId path
                        |> Result.bind (fun existing ->
                            if existing = record then Ok AlreadyStored else Error(IdentityConflict record.EvidenceId))

            let provenance (testId: string) =
                let dir = provenanceDirectory root testId
                if not (Directory.Exists dir) then Ok []
                else Directory.EnumerateFiles(dir, "*.json") |> Seq.sort |> Seq.map (readProvenanceFile testId) |> Seq.toList |> sequence

            Ok
                { Describe = "filesystem:" + root
                  Put = put
                  TryGet = tryGet
                  List = list
                  Accept = accept
                  Acceptances = acceptances
                  PutProvenance = putProvenance
                  Provenance = provenance }
