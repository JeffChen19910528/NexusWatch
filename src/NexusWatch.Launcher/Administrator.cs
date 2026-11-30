using System.Security.Cryptography;

namespace NexusWatch.Launcher;

internal sealed record AdministratorCredentials(string Email, string Password, bool Generated);

/// <summary>Asks for the first administrator. There is no default password and it is never written to disk.</summary>
internal static class Administrator
{
    public const string DefaultEmail = "admin@nexuswatch.local";
    private const string Lower = "abcdefghijkmnpqrstuvwxyz";
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Digits = "23456789";

    /// <summary>Mirrors the server's password policy, so a weak password is refused here and not by a crash there.</summary>
    public static bool IsAcceptable(string password) =>
        password.Length >= 12 && password.Distinct().Count() >= 5
        && password.Any(char.IsAsciiLetterUpper) && password.Any(char.IsAsciiLetterLower) && password.Any(char.IsAsciiDigit);

    public static bool IsEmail(string value)
    {
        var at = value.IndexOf('@');
        return at > 0 && at == value.LastIndexOf('@') && at < value.Length - 1
               && value.All(c => char.IsAsciiLetterOrDigit(c) || "-._@+".Contains(c));
    }

    public static string GeneratePassword()
    {
        // One of each required class, the rest from all of them, then shuffled.
        var characters = new[] { Pick(Lower), Pick(Upper), Pick(Digits) }
            .Concat(Enumerable.Range(0, 17).Select(_ => Pick(Lower + Upper + Digits))).ToArray();
        RandomNumberGenerator.Shuffle(characters.AsSpan());
        var password = new string(characters);
        return IsAcceptable(password) ? password : GeneratePassword();
    }

    private static char Pick(string from) => from[RandomNumberGenerator.GetInt32(from.Length)];

    /// <summary>For unattended installs. Returns null when neither variable is set.</summary>
    public static AdministratorCredentials? FromEnvironment(Func<string, string?> environment)
    {
        var email = environment("NEXUSWATCH_ADMIN_EMAIL");
        var password = environment("NEXUSWATCH_ADMIN_PASSWORD");
        if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(password)) return null;
        if (!IsEmail(email ?? "") || !IsAcceptable(password ?? ""))
            throw new LauncherException(Text.Pick(
                "NEXUSWATCH_ADMIN_EMAIL or NEXUSWATCH_ADMIN_PASSWORD is invalid. " + Policy,
                "NEXUSWATCH_ADMIN_EMAIL 或 NEXUSWATCH_ADMIN_PASSWORD 不符合規定。" + Policy));
        return new(email!, password!, Generated: false);
    }

    private static string Policy => Text.Pick(
        "The password needs at least 12 characters with upper case, lower case and a digit.",
        "密碼至少 12 個字元，需包含大寫、小寫英文字母與數字。");

    public static AdministratorCredentials Prompt()
    {
        if (Console.IsInputRedirected)
            throw new LauncherException(Text.Pick(
                "First start without a keyboard: set NEXUSWATCH_ADMIN_EMAIL and NEXUSWATCH_ADMIN_PASSWORD.",
                "無法輸入的環境第一次啟動時，請設定 NEXUSWATCH_ADMIN_EMAIL 與 NEXUSWATCH_ADMIN_PASSWORD。"));

        Console.WriteLine();
        Console.WriteLine(Text.Pick("First start: create the administrator account.", "第一次啟動：建立系統管理員帳號。"));
        string email;
        while (true)
        {
            Console.Write(Text.Pick($"  E-mail [{DefaultEmail}]: ", $"  電子郵件 [{DefaultEmail}]："));
            email = ReadLine().Trim();
            if (email.Length == 0) email = DefaultEmail;
            if (IsEmail(email)) break;
            Console.WriteLine(Text.Pick("  That is not an e-mail address.", "  這不是有效的電子郵件格式。"));
        }
        while (true)
        {
            Console.Write(Text.Pick("  Password (press Enter to generate one): ", "  密碼（直接按 Enter 由系統產生）："));
            var password = ReadSecret();
            if (password.Length == 0) return new(email, GeneratePassword(), Generated: true);
            if (!IsAcceptable(password)) { Console.WriteLine("  " + Policy); continue; }
            Console.Write(Text.Pick("  Repeat the password: ", "  再輸入一次密碼："));
            if (ReadSecret() == password) return new(email, password, Generated: false);
            Console.WriteLine(Text.Pick("  The passwords differ.", "  兩次輸入的密碼不同。"));
        }
    }

    private static string ReadLine() =>
        Console.ReadLine() ?? throw new OperationCanceledException();

    private static string ReadSecret()
    {
        var value = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return value.ToString(); }
            if (key.Key == ConsoleKey.Backspace) { if (value.Length > 0) value.Length--; }
            else if (!char.IsControl(key.KeyChar)) value.Append(key.KeyChar);
        }
    }
}
