using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace MiniScada.Infrastructure.Projects;

/// <summary>Cifra segredos antes de irem para o disco.</summary>
public interface ISecretProtector
{
    string Protect(string plain);
    string Unprotect(string cipher);
}

/// <summary>DPAPI do Windows: só o mesmo usuário, na mesma máquina, consegue decifrar.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretProtector : ISecretProtector
{
    public string Protect(string plain) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser));

    public string Unprotect(string cipher) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(cipher), null, DataProtectionScope.CurrentUser));
}
