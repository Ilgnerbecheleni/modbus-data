namespace MiniScada.Application.Contracts;

/// <summary>Nomes das mensagens. Devem ser iguais aos de <c>frontend/src/bridge/contracts.ts</c> (há um teste que confere).</summary>
public static class MessageTypes
{
    /// <summary>Pedidos da tela, sempre respondidos com o mesmo Type.</summary>
    public static class Requests
    {
        public const string AppGetState = "app.getState";
        public const string ConnectionSave = "connection.save";
        public const string ConnectionStart = "connection.start";
        public const string ConnectionStop = "connection.stop";
        public const string TagSave = "tag.save";
        public const string TagDelete = "tag.delete";
        public const string CommandWrite = "command.write";
        public const string CommandPulse = "command.pulse";
        public const string DashboardSave = "dashboard.save";
        public const string DashboardDelete = "dashboard.delete";
        public const string DbSave = "db.save";
        public const string DbTest = "db.test";
        public const string DbPickSqliteFile = "db.pickSqliteFile";
        public const string HistorianSave = "historian.save";
        public const string HistoryQuery = "history.query";
        public const string HistoryList = "history.list";
        public const string HistoryExport = "history.export";
        public const string AlertSaveEmail = "alert.saveEmail";
        public const string AlertTestEmail = "alert.testEmail";
        public const string AlertSaveRule = "alert.saveRule";
        public const string AlertDeleteRule = "alert.deleteRule";
        public const string AuditList = "audit.list";
        public const string DemoLoad = "demo.load";
    }

    /// <summary>Avisos do C#, enviados quando algo acontece.</summary>
    public static class Events
    {
        public const string TagValues = "tag.values";
        public const string ConnectionStatus = "connection.status";
        public const string AlertStatus = "alert.status";
        public const string LogEntry = "log.entry";
        public const string HistorianStatus = "historian.status";
    }
}
