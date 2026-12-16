#!/usr/bin/env dotnet
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:property PublishAot=false
#:project ../libs/templates/ACommerce.Templates.Customer.Marketplace/ACommerce.Templates.Customer.Marketplace.csproj
// Default: read-only preview. Apply requires count, host and a checked production email provider.
// --expires-at yyyy-MM-dd means end of that day in the platform zone, stored as UTC.

using System.Data;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ACommerce.Kit.Auth;
using ACommerce.Kit.Subscriptions;
using ACommerce.Templates.Customer.Marketplace.Services.Incubator;
using Npgsql;
using NpgsqlTypes;

return await Migration.RunAsync(args);

static class Migration
{
    const string Tenants = "mt_doc_tenant";
    const string Users = "mt_doc_studiouser";
    const string Plans = "mt_doc_tenantplan";
    static readonly string[] Tables = [Tenants, Users, Plans];

    public static async Task<int> RunAsync(string[] args)
    {
        var committed = false;
        try
        {
            var options = Options.Read(args);
            if (options.Help)
            {
                Console.WriteLine("dotnet run scripts/manage-current-stores.cs -- [--owner-email EMAIL] [--expires-at DATE] [--apply --confirm N --expected-host HOST --email-provider-confirmed] [--backup-dir PATH]");
                Console.WriteLine("العرض الافتراضي بلا كتابة. البريد يتطلب قناة إرسال إنتاجية مفحوصة، ولا يكفي AuthChannel.");
                Console.WriteLine("طبّق في نافذة صيانة توقف الكتابات إلى إعدادات المتاجر والاشتراكات حتى لا يحفظ طلب قديم نسخة سبقت النقل.");
                return 0;
            }
            var cs = Environment.GetEnvironmentVariable("ConnectionStrings__Postgres");
            if (string.IsNullOrWhiteSpace(cs)) throw new Failure("ConnectionStrings__Postgres غير مضبوط؛ لم يُفتح اتصال.");
            var builder = new NpgsqlConnectionStringBuilder(cs);
            if (options.Apply && CurrentStoreMigration.ApplyRefusal(1, 1, options.ExpectedHost, builder.Host,
                    options.EmailConfirmed) is { } preflight)
                throw new Failure(preflight);
            builder.IncludeErrorDetail = false;
            builder.LogParameters = false;
            await using var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync();
            await using var tx = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            if (!options.Apply) await ExecuteAsync(connection, tx, "SET TRANSACTION READ ONLY");
            await ExecuteAsync(connection, tx, "SET LOCAL lock_timeout = '10s'");
            var schema = await DiscoverAsync(connection, tx);
            var stores = await ReadAsync(connection, tx, schema[Tenants], options.Apply);
            var users = await ReadAsync(connection, tx, schema[Users], options.Apply, options.Email);
            var plans = await ReadAsync(connection, tx, schema[Plans], options.Apply);
            CheckOwner(users, options.Email);
            if (stores.Count == 0) throw new Failure("no_stores_checked");
            var owner = Guid.Parse(users.Single().Id);
            var now = await NowAsync(connection, tx);
            DateTime? expires;
            try { expires = CurrentStoreMigration.ReadExpiry(options.Expires, now); }
            catch (InvalidOperationException e) when (e.Message is CurrentStoreMigration.ExpiryInvalid or CurrentStoreMigration.ExpiryPast)
            { throw new Failure(e.Message); }
            var planById = plans.ToDictionary(p => p.Id, StringComparer.Ordinal);
            var changes = new List<Change>();
            var refusals = new List<string>();
            var needsExpiry = 0;
            foreach (var store in stores)
            {
                var patch = CurrentStoreMigration.StorePatch(store.Data, owner);
                if (patch.Count > 0) changes.Add(new(schema[Tenants], store.Id, store.Data, patch));
                planById.TryGetValue(store.Id, out var plan);
                var activation = CurrentStoreMigration.Plan(store.Id, plan?.Data, now, expires, owner);
                if (activation.NeedsExpiry) needsExpiry++;
                if (activation.Refusal is { } refusal) refusals.Add($"{store.Id}: {refusal}");
                if (activation.Changes) changes.Add(new(schema[Plans], store.Id, plan?.Data, activation.Patch!));
            }
            var user = users.Single();
            if (user.Data["IsPlatformAdmin"]?.GetValue<bool>() != true)
                changes.Add(new(schema[Users], user.Id, user.Data, new JsonObject { ["IsPlatformAdmin"] = true }));

            Console.WriteLine($"{(options.Apply ? "APPLY" : "PREVIEW read-only")} · متاجر مفحوصة: {stores.Count} · حساب المالك: {owner}");
            foreach (var store in stores)
                Console.WriteLine($"store={store.Id} owner={store.Data["OwnerUserId"]?.GetValue<string>() ?? "(absent)"} -> {owner}");
            Console.WriteLine($"خطط تحتاج تاريخاً صريحاً: {needsExpiry} · تغييرات وثائق: {changes.Count}");
            Console.WriteLine("السعر 0 للخطط manual الجديدة يعني لم يُحدد، لا باقة مجانية. لا ربط لحسابات الهاتف بالبريد.");
            foreach (var refusal in refusals) Console.WriteLine($"BLOCKED {refusal}");
            if (!options.Apply)
            {
                await tx.RollbackAsync();
                Console.WriteLine("PREVIEW COMPLETE: لم تُكتب بيانات أو نسخة rollback؛ التطبيق يتطلب --email-provider-confirmed بعد فحص قناة الإنتاج.");
                return 2;
            }
            if (CurrentStoreMigration.ApplyRefusal(stores.Count, options.Confirm, options.ExpectedHost,
                    connection.Host, options.EmailConfirmed) is { } guard) throw new Failure(guard);
            if (refusals.Count > 0)
                throw new Failure("رُفض التطبيق كله: أصلح BLOCKED؛ لا يمكن تمديد ترتيب PayPal حي أو اختلاق أجل.");
            if (expires is { } deadline && deadline < await NowAsync(connection, tx))
                throw new Failure(CurrentStoreMigration.ExpiryPast);

            if (changes.Count > 0)
            {
                var backup = Backup(options.BackupDir, stores, planById, user, changes);
                Console.WriteLine($"ROLLBACK SAVED (0600): {backup}");
                foreach (var change in changes) await ApplyAsync(connection, tx, change);
            }
            await VerifyAsync(connection, tx, schema, stores, owner, options.Email, changes, exact: true);
            await tx.CommitAsync();
            committed = true;
            await using var verifyTx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
            await ExecuteAsync(connection, verifyTx, "SET TRANSACTION READ ONLY");
            await VerifyAsync(connection, verifyTx, schema, stores, owner, options.Email, changes, exact: false);
            await verifyTx.RollbackAsync();
            Console.WriteLine($"SUCCESS: committed and verified · stores={stores.Count} documents_changed={changes.Count}{(changes.Count == 0 ? " · identical rerun: no writes or date/SetAt changes" : "")}");
            return 0;
        }
        catch (Failure e)
        {
            Console.Error.WriteLine($"FAILURE ({(committed ? "committed; post-transaction verification failed, review rollback" : "not committed; transaction disposed/rolled back")}): {e.Message}");
        }
        catch (PostgresException e)
        {
            Console.Error.WriteLine($"FAILURE ({(committed ? "commit completed; verification failed" : "no successful commit; transaction rolled back")}): PostgreSQL SQLSTATE={e.SqlState}; تفاصيل الاتصال والبيانات محجوبة. لا إعادة محاولة تلقائية.");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"FAILURE ({(committed ? "committed or commit outcome uncertain; verify before retry" : "no confirmed commit; verify database state before retry")}): {e.GetType().Name}; التفاصيل محجوبة.");
        }
        return 1;
    }

    static void CheckOwner(List<Row> users, string email)
    {
        var matches = users.Select(u => (Guid.Parse(u.Id), u.Data["Email"]?.GetValue<string>() ?? "", u.Deleted)).ToList();
        if (CurrentStoreMigration.OwnerRefusal(matches, email) is { } refusal) throw new Failure(refusal);
    }

    static async Task<Dictionary<string, Schema>> DiscoverAsync(NpgsqlConnection c, NpgsqlTransaction tx)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT table_name, column_name, udt_name, is_nullable, column_default
            FROM information_schema.columns
            WHERE table_schema = @schema AND table_name = ANY(@tables)
            """, c, tx);
        cmd.Parameters.AddWithValue("schema", "platform");
        cmd.Parameters.AddWithValue("tables", Tables);
        var found = Tables.ToDictionary(t => t, t => new Schema(t));
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            found[reader.GetString(0)].Columns.Add(reader.GetString(1),
                new(reader.GetString(2), reader.GetString(3) == "YES", !reader.IsDBNull(4)));
        foreach (var table in found.Values)
        {
            if (table.Name == Users) table.Require("id", "uuid");
            else table.Require("id", "varchar", "text");
            table.Require("data", "jsonb");
            if (table.Name == Users)
            {
                table.Require("tenant_id", "varchar", "text");
                table.Require("mt_version", "uuid");
            }
            else if (table.Has("tenant_id")) throw new Failure("global_document_unexpected_tenant_id");
            if (table.Has("mt_version")) table.Require("mt_version", "uuid");
            if (table.Has("mt_deleted")) table.Require("mt_deleted", "bool");
            if (table.Has("mt_dotnet_type")) table.Require("mt_dotnet_type", "varchar", "text");
            if (table.Has("mt_last_modified")) table.Require("mt_last_modified", "timestamptz", "timestamp");
            if (table.Name == Plans && table.Columns.Any(x => !x.Value.Nullable && !x.Value.HasDefault
                    && x.Key is not ("id" or "data" or "mt_version" or "mt_dotnet_type" or "mt_last_modified")))
                throw new Failure("tenantplan_unknown_required_column");
        }
        return found;
    }

    static async Task<List<Row>> ReadAsync(NpgsqlConnection c, NpgsqlTransaction tx, Schema schema,
        bool locking, string? email = null)
    {
        var where = schema.Name == Users ? " WHERE tenant_id = @studio AND lower(btrim(data->>'Email')) = @email" : "";
        var deleted = schema.Has("mt_deleted") ? "COALESCE(mt_deleted, false)" : "false";
        await using var cmd = new NpgsqlCommand($"SELECT id::text, data::text, {deleted} FROM platform.{schema.Name}{where} ORDER BY id{(locking ? " FOR UPDATE" : "")}", c, tx);
        if (schema.Name == Users)
        {
            cmd.Parameters.AddWithValue("studio", CurrentStoreMigration.StudioTenant);
            cmd.Parameters.AddWithValue("email", email!);
        }
        var rows = new List<Row>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var id = reader.GetString(0);
            var data = JsonNode.Parse(reader.GetString(1))?.AsObject() ?? throw new Failure("document_not_object");
            var documentId = data["Id"]?.GetValue<string>();
            if (schema.Name == Users
                    ? !Guid.TryParse(documentId, out var parsed) || parsed != Guid.Parse(id)
                    : !string.Equals(id, documentId, StringComparison.Ordinal))
                throw new Failure("document_identity_mismatch");
            var erased = reader.GetBoolean(2) || data["DeletedAt"] is not null || data["IsDeleted"]?.GetValue<bool>() == true;
            if (schema.Name != Users && erased) throw new Failure("deleted_global_document_requires_review");
            rows.Add(new(id, data, erased));
        }
        return rows;
    }

    static async Task ApplyAsync(NpgsqlConnection c, NpgsqlTransaction tx, Change change)
    {
        var table = change.Schema;
        var metadata = Metadata(table);
        NpgsqlCommand cmd;
        if (change.Before is null)
        {
            var columns = "id, data";
            var values = "@id, @patch::jsonb";
            if (table.Has("mt_version")) { columns += ", mt_version"; values += ", @version"; }
            if (table.Has("mt_dotnet_type")) { columns += ", mt_dotnet_type"; values += ", @type"; }
            if (table.Has("mt_last_modified")) { columns += ", mt_last_modified"; values += ", clock_timestamp()"; }
            cmd = new($"INSERT INTO platform.{table.Name} ({columns}) VALUES ({values})", c, tx);
            if (table.Has("mt_dotnet_type")) cmd.Parameters.AddWithValue("type", typeof(TenantPlan).FullName!);
        }
        else
        {
            cmd = new($"UPDATE platform.{table.Name} SET data = data || @patch::jsonb{metadata} WHERE id = @id{(table.Name == Users ? " AND tenant_id = @studio" : "")} AND data = @before::jsonb", c, tx);
            cmd.Parameters.AddWithValue("before", NpgsqlDbType.Jsonb, change.Before.ToJsonString());
        }
        await using (cmd)
        {
            cmd.Parameters.AddWithValue("id", table.Name == Users ? (object)Guid.Parse(change.Id) : change.Id);
            cmd.Parameters.AddWithValue("patch", NpgsqlDbType.Jsonb, change.Patch.ToJsonString());
            if (table.Has("mt_version")) cmd.Parameters.AddWithValue("version", Guid.NewGuid());
            if (table.Name == Users) cmd.Parameters.AddWithValue("studio", CurrentStoreMigration.StudioTenant);
            if (await cmd.ExecuteNonQueryAsync() != 1) throw new Failure($"concurrent_change: {change.Id}");
        }
    }

    static string Metadata(Schema table) => (table.Has("mt_version") ? ", mt_version = @version" : "")
        + (table.Has("mt_last_modified") ? ", mt_last_modified = clock_timestamp()" : "");

    static async Task VerifyAsync(NpgsqlConnection c, NpgsqlTransaction tx, Dictionary<string, Schema> schema,
        List<Row> beforeStores, Guid owner, string email, List<Change> changes, bool exact)
    {
        var stores = await ReadAsync(c, tx, schema[Tenants], false);
        if (!stores.Select(s => s.Id).SequenceEqual(beforeStores.Select(s => s.Id))) throw new Failure("store_inventory_changed");
        var users = await ReadAsync(c, tx, schema[Users], false, email);
        CheckOwner(users, email);
        if (users.Single().Id != owner.ToString() || users.Single().Data["IsPlatformAdmin"]?.GetValue<bool>() != true)
            throw new Failure("owner_verification_failed");
        var plans = (await ReadAsync(c, tx, schema[Plans], false)).ToDictionary(p => p.Id);
        var now = await NowAsync(c, tx);
        foreach (var store in stores)
        {
            if (CurrentStoreMigration.StorePatch(store.Data, owner).Count > 0) throw new Failure($"store_verification_failed: {store.Id}");
            if (!plans.TryGetValue(store.Id, out var plan)
                || TenantPlanPolicy.Derive(plan.Data.Deserialize<TenantPlan>(), now) != TenantPlanState.Active)
                throw new Failure($"plan_verification_failed: {store.Id}");
        }
        foreach (var change in changes)
        {
            var live = change.Schema.Name == Users ? users.Single().Data
                : change.Schema.Name == Plans ? plans[change.Id].Data : stores.Single(s => s.Id == change.Id).Data;
            if (exact ? !JsonNode.DeepEquals(live, change.After) : !CurrentStoreMigration.AppliedFieldsMatch(live, change.Patch))
                throw new Failure($"applied_values_verification_failed: {change.Id}");
        }
    }

    static string Backup(string directory, List<Row> stores, Dictionary<string, Row> plans, Row user, List<Change> changes)
    {
        if (OperatingSystem.IsWindows()) throw new Failure("0600_backup_requires_unix");
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        var stem = Path.Combine(directory, $"current-stores-{DateTime.UtcNow:yyyyMMddTHHmmss}-{Guid.NewGuid():N}");
        var snapshot = new
        {
            Stores = stores.Select(s => new { s.Id, Before = CurrentStoreMigration.Fields(s.Data, ["OwnerUserId", "AuthChannel"]),
                TenantPlanBefore = plans.TryGetValue(s.Id, out var plan) ? plan.Data : null }),
            Admin = new { user.Id, Tenant = CurrentStoreMigration.StudioTenant, Before = CurrentStoreMigration.Fields(user.Data, ["IsPlatformAdmin"]) },
            Applied = changes.Select(ch => new { Table = ch.Schema.Name, ch.Id, ch.Patch })
        };
        WritePrivate(stem + ".rollback.json", JsonSerializer.Serialize(snapshot));
        var sql = new StringBuilder("BEGIN ISOLATION LEVEL SERIALIZABLE;\nSET LOCAL lock_timeout = '10s';\n");
        foreach (var change in changes.AsEnumerable().Reverse()) sql.AppendLine(Restore(change));
        sql.AppendLine("COMMIT;");
        WritePrivate(stem + ".restore.sql", sql.ToString());
        return stem;
    }

    static void WritePrivate(string path, string content)
    {
        if (OperatingSystem.IsWindows()) throw new Failure("0600_backup_requires_unix");
        using var file = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        });
        if (File.GetUnixFileMode(path) != (UnixFileMode.UserRead | UnixFileMode.UserWrite))
            throw new Failure("rollback_permissions_not_0600");
        file.Write(Encoding.UTF8.GetBytes(content));
        file.Flush(flushToDisk: true);
    }

    static string Restore(Change change)
    {
        var table = change.Schema;
        var id = SqlText(change.Id) + (table.Name == Users ? "::uuid" : "");
        var where = $"id = {id}" + (table.Name == Users ? $" AND tenant_id = {SqlText(CurrentStoreMigration.StudioTenant)}" : "");
        string command;
        if (change.Before is null)
            command = $"DELETE FROM platform.{table.Name} WHERE {where} AND data = {SqlJson(change.After)}";
        else
        {
            var keys = change.Patch.Select(p => p.Key).ToArray();
            var fields = "ARRAY[" + string.Join(",", keys.Select(SqlText)) + "]::text[]";
            var previous = CurrentStoreMigration.Fields(change.Before, keys);
            var guards = table.Name == Plans ? $"data = {SqlJson(change.After)}"
                : string.Join(" AND ", keys.Select(k =>
                    $"(data ? {SqlText(k)}) AND (data -> {SqlText(k)}) IS NOT DISTINCT FROM ({SqlJson(change.Patch)} -> {SqlText(k)})"));
            var metadata = Metadata(table).Replace("@version", $"'{Guid.NewGuid()}'::uuid", StringComparison.Ordinal);
            command = $"UPDATE platform.{table.Name} SET data = (data - {fields}) || {SqlJson(previous)}{metadata} WHERE {where} AND {guards}";
        }
        return $"DO $restore$ BEGIN {command}; IF NOT FOUND THEN RAISE EXCEPTION 'rollback guard failed'; END IF; END; $restore$;";
    }

    static string SqlText(string value) => $"convert_from(decode('{Convert.ToHexString(Encoding.UTF8.GetBytes(value))}', 'hex'), 'UTF8')";
    static string SqlJson(JsonObject value) => SqlText(value.ToJsonString()) + "::jsonb";

    static async Task<DateTime> NowAsync(NpgsqlConnection c, NpgsqlTransaction tx)
    {
        await using var cmd = new NpgsqlCommand("SELECT clock_timestamp()", c, tx);
        return (DateTime)(await cmd.ExecuteScalarAsync())!;
    }

    static async Task ExecuteAsync(NpgsqlConnection c, NpgsqlTransaction tx, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, c, tx);
        await cmd.ExecuteNonQueryAsync();
    }

    sealed record Row(string Id, JsonObject Data, bool Deleted);
    sealed record Change(Schema Schema, string Id, JsonObject? Before, JsonObject Patch)
    {
        public JsonObject After => Before is null ? Patch : CurrentStoreMigration.Merge(Before, Patch);
    }
    sealed record Column(string Type, bool Nullable, bool HasDefault);
    sealed class Schema(string name)
    {
        public string Name { get; } = name;
        public Dictionary<string, Column> Columns { get; } = new(StringComparer.Ordinal);
        public bool Has(string column) => Columns.ContainsKey(column);
        public void Require(string column, params string[] types)
        {
            if (!Columns.TryGetValue(column, out var value) || !types.Contains(value.Type))
                throw new Failure($"schema_missing_or_incompatible: platform.{Name}.{column}");
        }
    }
    sealed class Failure(string message) : Exception(message);
    sealed record Options(bool Apply, int? Confirm, string? ExpectedHost, bool EmailConfirmed,
        string Email, string? Expires, string BackupDir, bool Help)
    {
        public static Options Read(string[] args)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var flags = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < args.Length; i++)
            {
                var key = args[i];
                if (key is "--apply" or "--email-provider-confirmed" or "--help")
                { if (!flags.Add(key)) throw new Failure("duplicate_option"); }
                else if (key is "--confirm" or "--expected-host" or "--owner-email" or "--expires-at" or "--backup-dir")
                {
                    if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal)
                        || string.IsNullOrWhiteSpace(args[i]) || !values.TryAdd(key, args[i])) throw new Failure("missing_or_duplicate_option_value");
                }
                else throw new Failure("unknown_option");
            }
            int? confirm = null;
            if (values.TryGetValue("--confirm", out var raw))
            {
                if (!int.TryParse(raw, out var count) || count < 1) throw new Failure("invalid_confirm_count");
                confirm = count;
            }
            var email = EmailAddress.Normalize(values.GetValueOrDefault("--owner-email", CurrentStoreMigration.DefaultOwnerEmail));
            if (!EmailAddress.IsValid(email)) throw new Failure("owner_email_invalid");
            return new(flags.Contains("--apply"), confirm, values.GetValueOrDefault("--expected-host"),
                flags.Contains("--email-provider-confirmed"), email, values.GetValueOrDefault("--expires-at"),
                values.GetValueOrDefault("--backup-dir", "backups"), flags.Contains("--help"));
        }
    }
}
