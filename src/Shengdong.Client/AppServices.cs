using Shengdong.Shared;

namespace Shengdong.Client;

public static class AppServices
{
    public static ApiClient Api { get; } = new();
    public static ClientSettings Settings { get; private set; } = LocalStore.Load();
    public static string CurrentRole { get; private set; } = "";
    public static UserDto? CurrentUser => Api.User;

    /// <summary>听力语速，-2 约等于 0.8 倍速，0 为正常，2 约等于 1.2 倍速。</summary>
    public static int SpeechRate
    {
        get => Math.Clamp(Settings.SpeechRate, -4, 4);
        set
        {
            var clamped = Math.Clamp(value, -4, 4);
            if (Settings.SpeechRate == clamped)
            {
                return;
            }

            Settings.SpeechRate = clamped;
            LocalStore.Save(Settings);
        }
    }

    public static void Initialize()
    {
        try
        {
            Api.Configure(Settings.ServerUrl);
        }
        catch
        {
            Settings.ServerUrl = "http://localhost:5180";
            Api.Configure(Settings.ServerUrl);
        }
    }

    public static void RememberServer(string serverUrl)
    {
        Api.Configure(serverUrl);
        Settings.ServerUrl = Api.BaseUrl;
        LocalStore.Save(Settings);
    }

    public static async Task<bool> TryRestoreSessionAsync(string role, CancellationToken ct = default)
    {
        Initialize();
        var token = role == Roles.Teacher ? Settings.TeacherToken : Settings.StudentToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        try
        {
            Api.SetToken(token);
            var user = await Api.GetMeAsync(ct);
            if (!string.Equals(user.Role, role, StringComparison.Ordinal))
            {
                ClearStoredToken(role);
                Api.ClearSession();
                return false;
            }

            Api.RestoreSession(token, user);
            CurrentRole = role;
            return true;
        }
        catch
        {
            Api.ClearSession();
            return false;
        }
    }

    public static void SaveLogin(AuthResponse auth, string role)
    {
        Api.SetSession(auth);
        CurrentRole = role;
        if (role == Roles.Teacher)
        {
            Settings.TeacherToken = auth.Token;
        }
        else
        {
            Settings.StudentToken = auth.Token;
        }

        LocalStore.Save(Settings);
    }

    public static async Task LogoutAsync()
    {
        await Api.LogoutAsync();
        if (CurrentRole == Roles.Teacher)
        {
            Settings.TeacherToken = null;
        }
        else if (CurrentRole == Roles.Student)
        {
            Settings.StudentToken = null;
        }

        LocalStore.Save(Settings);
        CurrentRole = "";
    }

    public static void ClearStoredToken(string role)
    {
        if (role == Roles.Teacher)
        {
            Settings.TeacherToken = null;
        }
        else if (role == Roles.Student)
        {
            Settings.StudentToken = null;
        }

        LocalStore.Save(Settings);
    }

    public static void SignOutLocal()
    {
        if (CurrentRole == Roles.Teacher)
        {
            Settings.TeacherToken = null;
        }
        else if (CurrentRole == Roles.Student)
        {
            Settings.StudentToken = null;
        }

        LocalStore.Save(Settings);
        Api.ClearSession();
        CurrentRole = "";
    }
}
