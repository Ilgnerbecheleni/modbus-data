/**
 * Espelho em TypeScript dos contratos de MiniScada.Application/Contracts.
 * Ao mudar um lado, mude o outro.
 */

// ---------- Tags e valores ----------
export type ReadFunction = 'coil' | 'discreteInput' | 'holdingRegister' | 'inputRegister';
export type WriteFunction = 'writeSingleCoil' | 'writeSingleRegister' | 'writeMultipleRegisters';
export type TagDataType = 'bool' | 'int16' | 'uInt16' | 'int32' | 'float32';
export type ByteOrder = 'none' | 'wordSwap' | 'byteSwap' | 'wordAndByteSwap';
export type TagAccess = 'readOnly' | 'readWrite';
export type Quality = 'good' | 'stale' | 'bad';
export type ConnectionStatus = 'offline' | 'reconnecting' | 'online';

export interface TagConfig {
  id: string;
  name: string;
  description: string | null;
  /** Endereço do protocolo, começando em 0. */
  address: number;
  readFunction: ReadFunction;
  writeFunction: WriteFunction | null;
  dataType: TagDataType;
  byteOrder: ByteOrder;
  bitIndex: number | null;
  gain: number;
  offset: number;
  unit: string;
  decimalPlaces: number;
  access: TagAccess;
  writeMin: number | null;
  writeMax: number | null;
  enabled: boolean;
  historize: boolean;
  deadband: number | null;
  /** Calculados no C#; ignorados quando enviados de volta. */
  readonly isBitArea?: boolean;
  readonly length?: number;
  readonly modiconReference?: string;
}

export interface ModbusValue {
  tagId: string;
  tagName: string;
  /** ISO 8601 */
  timestamp: string;
  quality: Quality;
  rawValue: number | null;
  scaledValue: number | null;
  error: string | null;
}

export interface ModbusConnectionConfig {
  host: string;
  port: number;
  unitId: number;
  timeoutMs: number;
  pollingIntervalMs: number;
  autoConnect: boolean;
  /** Usa o CLP simulado que vem no programa. */
  useSimulator: boolean;
}

export interface ConnectionStatusChanged {
  status: ConnectionStatus;
  message: string | null;
  since: string;
}

// ---------- Dashboards ----------
export interface GridPosition { x: number; y: number; w: number; h: number }
export interface AlarmLimits { low: number | null; high: number | null }
export interface GaugeBand { from: number; to: number; color: string }

/** Mesmos nomes do enum ProcessIcon no C#. */
export type ProcessIcon =
  | 'none'
  | 'humidity' | 'temperature' | 'thermometer' | 'cooling' | 'wind' | 'light' | 'rain' | 'sound'
  | 'electricity' | 'energy' | 'battery' | 'solar' | 'lamp' | 'frequency'
  | 'pressure' | 'level' | 'flow' | 'volume' | 'water' | 'fuel' | 'gas' | 'steam' | 'filter'
  | 'motor' | 'fan' | 'speed' | 'vibration' | 'heater' | 'robot' | 'maintenance'
  | 'production' | 'counter' | 'weight' | 'time' | 'distance' | 'percent' | 'target' | 'factory' | 'truck'
  | 'chemistry' | 'ph' | 'dosing' | 'agriculture' | 'environment' | 'grain' | 'dairy' | 'beverage' | 'recycling'
  | 'safety' | 'warning' | 'siren' | 'radiation' | 'door' | 'people';

interface WidgetBase {
  id: string;
  title: string;
  color: string;
  tagId: string | null;
  position: GridPosition;
}
interface ControlBase extends WidgetBase { requireConfirmation: boolean }

export type WidgetConfig =
  | (WidgetBase & { type: 'numericCard'; icon: ProcessIcon; alarm: AlarmLimits | null; showTimestamp: boolean })
  | (WidgetBase & { type: 'gauge'; min: number; max: number; bands: GaugeBand[]; alarm: AlarmLimits | null })
  /** min é o tanque vazio e max é o cheio, na unidade da tag. */
  | (WidgetBase & { type: 'tank'; min: number; max: number; alarm: AlarmLimits | null })
  | (WidgetBase & { type: 'statusLed'; onText: string; offText: string; onColor: string; offColor: string })
  | (WidgetBase & { type: 'trend'; maxPoints: number; alarm: AlarmLimits | null })
  | (ControlBase & { type: 'commandButton'; mode: 'pulse' | 'latched'; onValue: number; offValue: number; pulseMs: number })
  | (ControlBase & { type: 'toggleSwitch'; onText: string; offText: string })
  | (ControlBase & { type: 'setpoint'; input: 'numeric' | 'slider'; min: number; max: number; step: number });

export interface DashboardLayout {
  schemaVersion: number;
  id: string;
  name: string;
  order: number;
  columns: number;
  cellHeightPx: number;
  widgets: WidgetConfig[];
}

// ---------- Banco e histórico ----------
export type DbProvider = 'sqlite' | 'sqlServer' | 'mySql' | 'postgreSql';
export interface SqliteSettings { filePath: string }

interface ExternalDbBase {
  host: string;
  port: number;
  database: string;
  username: string;
  trustServerCertificate: boolean;
}
export interface DbConfigView {
  provider: DbProvider;
  sqlite: SqliteSettings;
  external: ExternalDbBase & { hasPassword: boolean };
}
export interface DbConfigInput {
  provider: DbProvider;
  sqlite: SqliteSettings;
  /** password: null mantém a senha já salva. */
  external: ExternalDbBase & { password: string | null };
}
export interface HistorianConfig {
  enabled: boolean;
  mode: 'interval' | 'onChange';
  intervalMs: number;
  defaultDeadband: number;
}
export type ConnectionFailure =
  | 'invalidConfig' | 'hostNotFound' | 'hostUnreachable' | 'portClosed' | 'timeout'
  | 'authentication' | 'databaseNotFound' | 'certificate' | 'file' | 'other';

export interface ConnectionTestResult {
  success: boolean;
  latencyMs: number | null;
  serverVersion: string | null;
  failure: ConnectionFailure | null;
  /** Mensagem técnica exata do driver. */
  errorMessage: string | null;
  /** O que conferir, em linguagem de operador. */
  hint: string | null;
}

// ---------- Consulta do histórico ----------
export interface HistoryQuery {
  tagIds: string[];
  /** ISO 8601 */
  from: string;
  to: string;
}
/** Uma por tag. Os pontos são resumidos; as estatísticas usam todas as leituras. */
export interface HistorySeries {
  tagId: string;
  /** t em milissegundos desde 1970; v nulo interrompe a linha. */
  points: { t: number; v: number | null }[];
  stats: { count: number; min: number; max: number; average: number } | null;
}
export interface HistoryReading { tagId: string; timestamp: string; value: number | null; quality: Quality }
export type CsvLayout = 'tagPerColumn' | 'readingPerRow';
export type CsvFormat = 'brazilian' | 'international';

// ---------- Alertas por e-mail ----------
export type AlertCondition = 'above' | 'below' | 'on' | 'off';
export type SmtpSecurity = 'startTls' | 'tls' | 'none';

export interface AlertRule {
  id: string;
  name: string;
  tagId: string;
  condition: AlertCondition;
  /** Só para above e below. */
  limit: number;
  /** Quanto o valor precisa voltar além do limite para o alerta terminar. */
  hysteresis: number;
  delaySeconds: number;
  /** 0 envia uma vez só. */
  repeatMinutes: number;
  notifyOnReturn: boolean;
  enabled: boolean;
}

interface EmailConfigBase {
  enabled: boolean;
  host: string;
  port: number;
  security: SmtpSecurity;
  username: string;
  fromAddress: string;
  fromName: string;
  recipients: string[];
}
export type EmailConfigView = EmailConfigBase & { hasPassword: boolean };
/** password: null mantém a senha já salva. */
export type EmailConfigInput = EmailConfigBase & { password: string | null };

export interface AlertStatus {
  activeRules: string[];
  /** Avisos esperando o servidor SMTP voltar. */
  pending: number;
  lastSentAt: string | null;
  lastError: string | null;
}
export interface AlertsView { email: EmailConfigView; rules: AlertRule[]; status: AlertStatus }
export interface EmailTestResult { success: boolean; hint: string | null; errorMessage: string | null }

// ---------- Demais payloads ----------
export interface AppState {
  connection: ModbusConnectionConfig;
  status: ConnectionStatusChanged;
  tags: TagConfig[];
  values: ModbusValue[];
  dashboards: DashboardLayout[];
  database: DbConfigView;
  historian: HistorianConfig;
  historianStatus: HistorianStatus;
  alerts: AlertsView;
  logs: LogEntry[];
}
export interface HistorianStatus {
  state: 'disabled' | 'recording' | 'error';
  message: string | null;
  /** Registros esperando na memória até o banco voltar. */
  pending: number;
}
export interface CommandAuditEntry {
  timestamp: string;
  tagName: string;
  commandValue: number;
  status: 'success' | 'failed';
  errorMessage: string | null;
}
export interface LogEntry {
  timestamp: string;
  level: 'info' | 'warning' | 'error';
  source: string;
  message: string;
}

// ---------- Mapa de mensagens ----------
/** Cada pedido com o que envia e o que recebe. */
export interface RequestMap {
  'app.getState': { payload: null; result: AppState };
  'connection.save': { payload: ModbusConnectionConfig; result: ModbusConnectionConfig };
  'connection.start': { payload: null; result: null };
  'connection.stop': { payload: null; result: null };
  'tag.save': { payload: TagConfig; result: TagConfig };
  'tag.delete': { payload: { id: string }; result: null };
  'command.write': { payload: { tagId: string; value: number }; result: null };
  'command.pulse': { payload: { tagId: string; onValue: number; offValue: number; durationMs: number }; result: null };
  'dashboard.save': { payload: DashboardLayout; result: DashboardLayout };
  'dashboard.delete': { payload: { id: string }; result: null };
  'db.save': { payload: DbConfigInput; result: DbConfigView };
  'db.test': { payload: DbConfigInput; result: ConnectionTestResult };
  'db.pickSqliteFile': { payload: null; result: { filePath: string | null } };
  'historian.save': { payload: HistorianConfig; result: HistorianConfig };
  'history.query': { payload: HistoryQuery; result: HistorySeries[] };
  'history.list': { payload: HistoryQuery; result: HistoryReading[] };
  /** Abre a janela de salvar; filePath é nulo quando o usuário cancela. */
  'history.export': { payload: HistoryQuery & { layout: CsvLayout; format: CsvFormat }; result: { filePath: string | null; rows: number } };
  'alert.saveEmail': { payload: EmailConfigInput; result: EmailConfigView };
  /** Envia uma mensagem de verdade aos destinatários informados. */
  'alert.testEmail': { payload: EmailConfigInput; result: EmailTestResult };
  'alert.saveRule': { payload: AlertRule; result: AlertRule };
  'alert.deleteRule': { payload: { id: string }; result: null };
  'audit.list': { payload: { limit: number }; result: CommandAuditEntry[] };
  /** Cria tags e telas de exemplo e liga o CLP simulado. Só em projeto vazio. */
  'demo.load': { payload: null; result: AppState };
}

export interface EventMap {
  'tag.values': { values: ModbusValue[] };
  'connection.status': ConnectionStatusChanged;
  'alert.status': AlertStatus;
  'log.entry': LogEntry;
  'historian.status': HistorianStatus;
}

// ---------- Envelopes ----------
export type BridgeErrorCode =
  | 'invalidMessage' | 'unknownType' | 'validation' | 'notFound'
  | 'deviceOffline' | 'writeRejected' | 'internal';

export interface BridgeError {
  code: BridgeErrorCode;
  message: string;
  fields: { field: string; message: string }[] | null;
}

export type BridgeRequest = {
  [K in keyof RequestMap]: { id: string; type: K; payload: RequestMap[K]['payload'] };
}[keyof RequestMap];

export type BridgeResponse = {
  [K in keyof RequestMap]:
    | { kind: 'response'; id: string; type: K; ok: true; payload: RequestMap[K]['result']; error: null }
    | { kind: 'response'; id: string; type: K; ok: false; payload: null; error: BridgeError };
}[keyof RequestMap];

export type BridgeEvent = {
  [K in keyof EventMap]: { kind: 'event'; type: K; payload: EventMap[K] };
}[keyof EventMap];
