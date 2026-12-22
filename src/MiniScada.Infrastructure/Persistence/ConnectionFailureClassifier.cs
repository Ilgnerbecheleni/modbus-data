using System.Net.Sockets;
using System.Security.Authentication;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using MiniScada.Application.Contracts;
using MySqlConnector;
using Npgsql;

namespace MiniScada.Infrastructure.Persistence;

/// <summary>Traduz as exceções de cada driver para um motivo comum, sem perder a mensagem técnica.</summary>
internal static class ConnectionFailureClassifier
{
    public static ConnectionTestResult ToResult(Exception exception)
    {
        var failure = Classify(exception);
        return new(false, null, null, failure, TechnicalMessage(exception), HintFor(failure));
    }

    private static ConnectionFailure Classify(Exception exception)
    {
        // A causa real costuma estar em uma exceção interna; a mais específica aparece primeiro.
        foreach (var ex in Chain(exception))
        {
            var known = ex switch
            {
                PostgresException { SqlState: "28P01" or "28000" } => ConnectionFailure.Authentication,
                PostgresException { SqlState: "3D000" } => ConnectionFailure.DatabaseNotFound,
                MySqlException { ErrorCode: MySqlErrorCode.AccessDenied } => ConnectionFailure.Authentication,
                // Usuário válido sem permissão no banco: o MySQL não diz se o banco existe.
                MySqlException { ErrorCode: MySqlErrorCode.UnknownDatabase or MySqlErrorCode.DatabaseAccessDenied } => ConnectionFailure.DatabaseNotFound,
                SqlException { Number: 18456 } => ConnectionFailure.Authentication,
                SqlException { Number: 4060 } => ConnectionFailure.DatabaseNotFound,
                SqlException { Number: -2 } => ConnectionFailure.Timeout,
                SqliteException or IOException { InnerException: null } or UnauthorizedAccessException => ConnectionFailure.File,
                AuthenticationException => ConnectionFailure.Certificate,
                SocketException socket => FromSocket(socket.SocketErrorCode),
                System.ComponentModel.Win32Exception win32 => FromSocket((SocketError)win32.NativeErrorCode),
                TimeoutException or OperationCanceledException => ConnectionFailure.Timeout,
                ArgumentException or NotSupportedException => ConnectionFailure.InvalidConfig,
                _ => ConnectionFailure.Other,
            };
            if (known is not ConnectionFailure.Other) return known;
        }

        // Servidor sem TLS não tem código próprio nesses drivers; resta o texto da mensagem.
        return Chain(exception).Any(ex => ex.Message.Contains("SSL", StringComparison.OrdinalIgnoreCase)
                                       || ex.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase))
            ? ConnectionFailure.Certificate
            : ConnectionFailure.Other;
    }

    private static ConnectionFailure FromSocket(SocketError error) => error switch
    {
        SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => ConnectionFailure.HostNotFound,
        SocketError.ConnectionRefused => ConnectionFailure.PortClosed,
        SocketError.HostUnreachable or SocketError.NetworkUnreachable or SocketError.HostDown => ConnectionFailure.HostUnreachable,
        SocketError.TimedOut => ConnectionFailure.Timeout,
        _ => ConnectionFailure.Other,
    };

    private static IEnumerable<Exception> Chain(Exception exception)
    {
        for (var ex = exception; ex is not null; ex = ex.InnerException) yield return ex;
    }

    /// <summary>Junta as mensagens internas, sem repetir trechos.</summary>
    private static string TechnicalMessage(Exception exception)
    {
        var parts = new List<string>();
        foreach (var message in Chain(exception).Select(ex => ex.Message.Trim()))
            if (!parts.Any(p => p.Contains(message, StringComparison.Ordinal))) parts.Add(message);
        return string.Join(" | ", parts);
    }

    private static string HintFor(ConnectionFailure failure) => failure switch
    {
        ConnectionFailure.InvalidConfig => "Confira os campos da configuração.",
        ConnectionFailure.HostNotFound => "Servidor não encontrado. Confira o nome ou use o IP.",
        ConnectionFailure.HostUnreachable => "Não há rota até o servidor. Confira cabo, rede e VPN.",
        ConnectionFailure.PortClosed => "O servidor respondeu, mas a porta está fechada. Confira a porta, se o banco está rodando e se aceita conexões TCP/IP.",
        ConnectionFailure.Timeout => "O servidor não respondeu a tempo. Confira o IP e se um firewall bloqueia a porta.",
        ConnectionFailure.Authentication => "Usuário ou senha recusados pelo servidor.",
        ConnectionFailure.DatabaseNotFound => "O banco não existe ou este usuário não tem acesso a ele.",
        ConnectionFailure.Certificate => "Não foi possível validar a conexão segura. Se a rede é confiável, marque a opção de confiar no servidor.",
        ConnectionFailure.File => "Não foi possível usar o arquivo. Confira se a pasta existe, se há permissão de gravação e se o arquivo é um banco SQLite.",
        _ => "Falha não reconhecida. Veja a mensagem técnica.",
    };
}
