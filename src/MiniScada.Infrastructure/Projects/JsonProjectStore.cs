using System.Security.Cryptography;
using System.Text.Json;
using MiniScada.Application.Serialization;
using MiniScada.Application.Services;

namespace MiniScada.Infrastructure.Projects;

/// <summary>Projeto em um arquivo JSON, com as senhas cifradas e uma cópia da versão anterior.</summary>
public sealed class JsonProjectStore(string directory, ISecretProtector secrets, EventLog log) : IProjectStore
{
    private const string Source = "Projeto";
    private static readonly JsonSerializerOptions Indented = new(ScadaJson.Options) { WriteIndented = true };

    private readonly string _file = Path.Combine(directory, "projeto.json");
    private string Backup => _file + ".bak";

    public async Task<ScadaProject> LoadAsync()
    {
        foreach (var path in new[] { _file, Backup })
        {
            if (!File.Exists(path)) continue;
            try
            {
                ScadaProject? project;
                await using (var stream = File.OpenRead(path))
                    project = await JsonSerializer.DeserializeAsync<ScadaProject>(stream, Indented);
                if (project is null) throw new JsonException("Arquivo vazio.");
                if (path == Backup) log.Warning(Source, "O projeto foi recuperado da cópia de segurança.");
                return WithPasswords(project, Decrypt(project.Database.External.Password, "do banco"), Decrypt(project.Email.Password, "do e-mail"));
            }
            catch (JsonException ex)
            {
                // Guarda o arquivo ilegível em vez de sobrescrevê-lo na próxima gravação.
                var kept = $"{path}.corrompido-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Move(path, kept, overwrite: true);
                log.Error(Source, $"Não foi possível ler {Path.GetFileName(path)}: {ex.Message} Uma cópia ficou em {kept}.");
            }
        }
        return new ScadaProject();
    }

    public async Task SaveAsync(ScadaProject project)
    {
        Directory.CreateDirectory(directory);
        var json = JsonSerializer.SerializeToUtf8Bytes(WithPasswords(project, Encrypt(project.Database.External.Password), Encrypt(project.Email.Password)), Indented);

        // Grava ao lado e troca de uma vez: uma queda de energia não deixa o arquivo pela metade.
        var temp = _file + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
        {
            await stream.WriteAsync(json);
            stream.Flush(flushToDisk: true);
        }
        if (File.Exists(_file)) File.Replace(temp, _file, Backup);
        else File.Move(temp, _file);
    }

    private string Encrypt(string plain) => plain.Length > 0 ? secrets.Protect(plain) : "";

    private string Decrypt(string cipher, string owner)
    {
        if (cipher.Length == 0) return "";
        try { return secrets.Unprotect(cipher); }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            log.Warning(Source, $"A senha {owner} foi cifrada em outro usuário ou computador. Digite-a de novo.");
            return "";
        }
    }

    private static ScadaProject WithPasswords(ScadaProject project, string database, string email) => project with
    {
        Database = project.Database with { External = project.Database.External with { Password = database } },
        Email = project.Email with { Password = email },
    };
}
