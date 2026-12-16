using VehicleVision.PleasanterTools.Core.Data;
using VehicleVision.PleasanterTools.Core.Web;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Web.Auth;

// Core.Web のパスキーの流れが使う受け口を、Core.Data のストアと本アプリの認証で満たす薄いアダプター。
// Core.Web と Core.Data は互いに参照しないため、橋渡しはアプリが行う（Core の認証とセッションの仕様書 3.10.12）。

/// <summary>パスキー（資格情報）の保管先。</summary>
internal sealed class PasskeyCredentialAdapter(IAdminPasskeyStore store) : IPasskeyCredentialStore
{
    public async Task<IReadOnlyList<PasskeyCredential>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        [.. (await store.ListForUserAsync(userId, cancellationToken).ConfigureAwait(false)).Select(Map)];

    public Task<int> CountForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        store.CountForUserAsync(userId, cancellationToken);

    public async Task<PasskeyCredential?> FindByCredentialIdAsync(byte[] credentialId, CancellationToken cancellationToken = default) =>
        await store.FindByCredentialIdAsync(credentialId, cancellationToken).ConfigureAwait(false) is { } found ? Map(found) : null;

    public Task<Guid?> AddAsync(NewPasskeyCredential p, CancellationToken cancellationToken = default) =>
        store.AddAsync(
            new NewAdminPasskey(p.UserId, p.CredentialId, p.PublicKey, p.SignCount, p.AaGuid, p.Transports, p.BackupEligible, p.BackedUp, p.Name),
            cancellationToken);

    public Task<bool> RenameAsync(Guid userId, Guid id, string name, CancellationToken cancellationToken = default) =>
        store.RenameAsync(userId, id, name, cancellationToken);

    public Task<bool> DeleteAsync(Guid userId, Guid id, CancellationToken cancellationToken = default) =>
        store.DeleteAsync(userId, id, cancellationToken);

    public Task<int> DeleteForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        store.DeleteForUserAsync(userId, cancellationToken);

    public Task<bool> RecordSignInAsync(Guid id, long previous, long next, bool backedUp, CancellationToken cancellationToken = default) =>
        store.RecordSignInAsync(id, previous, next, backedUp, cancellationToken);

    private static PasskeyCredential Map(AdminPasskey p) =>
        new(p.Id, p.UserId, p.CredentialId, p.PublicKey, p.SignCount, p.AaGuid, p.Transports, p.BackupEligible, p.BackedUp, p.Name, p.CreatedAt, p.LastUsedAt);
}

/// <summary>パスキーのチャレンジの保管先。</summary>
internal sealed class PasskeyChallengeAdapter(IAdminPasskeyChallengeStore store) : IPasskeyChallengeStore
{
    public Task StoreAsync(byte[] challenge, string purpose, Guid? userId, TimeSpan lifetime, CancellationToken cancellationToken = default) =>
        store.StoreAsync(challenge, purpose, userId, lifetime, cancellationToken);

    public Task<bool> ConsumeAsync(byte[] challenge, string purpose, Guid? userId, CancellationToken cancellationToken = default) =>
        store.ConsumeAsync(challenge, purpose, userId, cancellationToken);
}

/// <summary>管理者まわりの受け口。パスワードの再確認は、ログインと同じ失敗の数え上げ・締め出しを通す。</summary>
internal sealed class PasskeyAccountAdapter(
    AuthSettings settings, IAdminUserStore users, IAdminSessionStore sessions, TimeProvider time) : IPasskeyAccounts
{
    private static readonly PasswordHasher Hasher = new();

    public async Task<PasskeyAccount?> FindAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await users.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false) is { } u
            ? new PasskeyAccount(u.Id, u.LoginId, u.IsDisabled, u.IsLocked(time.GetUtcNow()))
            : null;

    public async Task<PasswordConfirmation> ConfirmPasswordAsync(Guid userId, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(password) || password.Length > PasswordPolicy.MaximumLength
            || await users.FindByIdAsync(userId, cancellationToken).ConfigureAwait(false) is not { } user)
        {
            return PasswordConfirmation.Rejected;
        }

        if (user.IsLocked(time.GetUtcNow()))
        {
            return PasswordConfirmation.Locked;
        }

        var found = await users.FindForLoginAsync(user.LoginId, cancellationToken).ConfigureAwait(false);
        if (found is { } f && Hasher.Verify(password, f.PasswordHash).Verified)
        {
            await users.RecordSuccessAsync(userId, cancellationToken).ConfigureAwait(false);
            return PasswordConfirmation.Confirmed;
        }

        await users.RecordFailureAsync(userId, settings.Password.LockoutThreshold, settings.Password.Lockout, cancellationToken).ConfigureAwait(false);
        return PasswordConfirmation.Rejected;
    }

    public Task RecordSignInSucceededAsync(Guid userId, CancellationToken cancellationToken = default) =>
        users.RecordSuccessAsync(userId, cancellationToken);

    public Task RevokeSessionsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        sessions.DeleteForUserAsync(userId, null, cancellationToken);

    /// <summary>
    /// 使えるログイン方法（最後のパスキーを消して締め出されないための判定）。パスワードは「方式 2 が有効」で数える。
    /// Pleasanter のログイン（方式 1）で作られた行は本人の知らないパスワードを持つが、本アプリには「パスワード設定済み」の印が無いので見分けない。
    /// その場合、方式 1 が有効なら別の方法で入れるので、締め出しにはならない。
    /// </summary>
    public Task<PasskeySignInMethods> GetSignInMethodsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new PasskeySignInMethods(settings.Password.Enabled, Saml: false, PleasanterSso: settings.Pleasanter.Enabled));
}

/// <summary>パスキーの監査イベントを監査ログへ残す。書けなくても操作は通す。</summary>
internal sealed class PasskeyAuditAdapter(IAuditLogStore store, ILogger<PasskeyAuditAdapter> logger) : IPasskeyAuditSink
{
    public async Task WriteAsync(PasskeyAuditEntry e, CancellationToken cancellationToken = default)
    {
        try
        {
            await store.WriteAsync(
                new AuditEntry(e.OccurredAt, e.Action, e.Succeeded, e.StatusCode, e.ActorKey, e.ActorLoginId, "AdminUser", e.TargetId, e.DetailJson, e.IpAddress),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to write a passkey audit event ({Action}).", LogText.Safe(e.Action));
        }
    }
}

/// <summary>パスキーの口が、本アプリのセッション・権限とつなぐ。</summary>
internal sealed class PasskeyHost(PasswordAuthService password, IAdminUserStore users) : IAdminPasskeyHost
{
    /// <summary>ログイン中（ゲートを通った Session の人）。全員が Administrator なので、復旧の権限も持つ。</summary>
    public ValueTask<AdminPasskeyCaller?> GetCallerAsync(HttpContext context) =>
        ValueTask.FromResult(
            AuthItems.Get(context) is { } me
                ? new AdminPasskeyCaller(me.UserId, me.LoginId, new HashSet<string>(StringComparer.Ordinal) { AdminPasskeyEndpoints.ResetPermission })
                : null);

    /// <summary>パスキーのログインに成功した人のセッションを張る。2 要素は満たす扱いで、途中（Pending）を経ない。</summary>
    public async Task SignInAsync(HttpContext context, PasskeySignedIn user, string via)
    {
        if (await users.FindByIdAsync(user.UserId, context.RequestAborted).ConfigureAwait(false) is { IsDisabled: false } found)
        {
            await password.StartSessionAsync(context, found, SessionVia.Passkey, context.RequestAborted).ConfigureAwait(false);
        }
    }
}
