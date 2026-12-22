# Mini-Supervisório Modbus TCP: arquitetura (Etapa 1)

## Camadas

A regra da arquitetura limpa é uma só: **as dependências apontam para dentro**. O núcleo não sabe que existem banco, rede ou tela.

```
Desktop ──► Infrastructure ──► Application ──► Domain
(WinForms,   (Modbus, SQL)      (contratos,     (tags, telas,
 WebView2)                       interfaces)     regras)
```

| Projeto | Responsabilidade | Pacotes NuGet |
|---|---|---|
| `MiniScada.Domain` | Modelos e regras: escala, limites, combinações válidas no Modbus | nenhum |
| `MiniScada.Application` | Contratos JSON; a partir da Etapa 2, interfaces como `IDataRepository` | System.Text.Json, Logging.Abstractions |
| `MiniScada.Infrastructure` | Implementações: repositórios (Etapa 2) e motor Modbus (Etapa 3) | FluentModbus, Dapper, Sqlite, SqlClient, MySqlConnector, Npgsql, ProtectedData |
| `MiniScada.Desktop` | Janela, WebView2 e montagem das dependências (Etapa 4) | WebView2, Hosting |
| `MiniScada.Tests` | Testes das regras e dos contratos | xunit |

As versões ficam em `Directory.Packages.props`.

## Estrutura de pastas

```
MiniScada/
├─ MiniScada.sln
├─ Directory.Build.props          versão do .NET e regras de compilação
├─ Directory.Packages.props       versões dos pacotes
├─ src/
│  ├─ MiniScada.Domain/
│  │  ├─ Common/ValidationError.cs
│  │  ├─ Tags/                    TagConfig e enums
│  │  ├─ Modbus/                  ModbusValue, ModbusConnectionConfig
│  │  ├─ Storage/                 DbConfig, HistorianConfig
│  │  └─ Dashboards/              DashboardLayout e os 7 widgets
│  ├─ MiniScada.Application/
│  │  ├─ Contracts/               envelopes, nomes e payloads das mensagens
│  │  └─ Serialization/           ScadaJson (regras únicas de JSON)
│  ├─ MiniScada.Infrastructure/   Etapa 2: Persistence/   Etapa 3: Modbus/
│  └─ MiniScada.Desktop/          Etapa 4: host e ponte   Etapa 5: wwwroot/
├─ frontend/src/bridge/contracts.ts   os mesmos contratos em TypeScript
└─ tests/MiniScada.Tests/
```

## Mensagens entre a tela e o C#

Há três envelopes. O `id` criado pela tela volta na resposta, o que permite usar `await` no JavaScript.

```jsonc
// Pedido (tela → C#)
{ "id": "a1", "type": "command.write", "payload": { "tagId": "…", "value": 85.5 } }

// Resposta de sucesso (C# → tela)
{ "kind": "response", "id": "a1", "type": "command.write", "ok": true, "payload": null, "error": null }

// Resposta de erro (C# → tela)
{ "kind": "response", "id": "a1", "type": "command.write", "ok": false, "payload": null,
  "error": { "code": "writeRejected", "message": "Valor acima do máximo permitido (200 °C).", "fields": null } }

// Evento (C# → tela, sem pedido)
{ "kind": "event", "type": "tag.values", "payload": { "values": [ … ] } }
```

| Pedido | Para que serve |
|---|---|
| `app.getState` | Carrega tudo ao abrir a tela |
| `connection.save`, `.start`, `.stop` | Configura e controla a conexão Modbus |
| `tag.save`, `tag.delete` | Cadastro de tags |
| `command.write`, `command.pulse` | Comandos do operador |
| `dashboard.save`, `dashboard.delete` | Criar, renomear, editar e excluir telas |
| `db.save`, `db.test`, `db.pickSqliteFile` | Banco e teste de conexão |
| `historian.save` | Liga a gravação e escolhe intervalo ou deadband |

Eventos: `tag.values`, `connection.status` e `log.entry`.

## Decisões que afetam a operação

1. **O C# valida toda escrita**, mesmo que a tela já tenha validado. Valor que não cabe no registrador é recusado, nunca truncado.
2. **O pulso é cronometrado no C#.** Se dependesse da tela, um travamento entre o `1` e o `0` deixaria a saída acionada. Resta o caso de a rede cair no meio do pulso: comandos críticos devem ter o reset também no CLP.
3. **Bit de holding register é somente leitura.** Escrever um bit exigiria ler e regravar a palavra inteira, podendo desfazer uma mudança do CLP. Para comandar, use um coil ou o registrador inteiro.
4. **Valores de 32 bits só são escritos com a função 16**, que envia os dois registradores juntos.
5. **O endereço salvo começa em 0.** O `40001` do manual é o endereço 0; a tela mostrará os dois formatos.
6. **A senha do banco não vai para a tela** (que recebe apenas `hasPassword`) nem aparece em log.
7. **Leitura antiga não se passa por atual.** Se a conexão cai, o valor vira `stale` e mantém o horário original.
8. **FluentModbus em vez de NModbus**: seus métodos assíncronos aceitam `CancellationToken`, o que ajuda no timeout e na parada do polling.

## C# para quem vem do TypeScript

| Neste projeto | Equivalente em TypeScript |
|---|---|
| `record` com `init` | objeto com campos `readonly` |
| `tag with { Gain = 2 }` | `{ ...tag, gain: 2 }` |
| `required` | propriedade sem `?` |
| `double?` | `number \| null` |
| `abstract record WidgetConfig` e filhos | união discriminada por `type` |
| `valor is { } x` | `if (valor != null) { const x = valor }` |
| `out` em `TryToRaw` | devolver `{ ok, raw, error }` |

A diferença principal: os tipos do TypeScript somem ao compilar, e os do C# continuam existindo em execução. Por isso um JSON com `"value": "10"` é recusado na leitura, sem precisar de uma biblioteca como o Zod.

Boa ordem de leitura: `TagConfig.cs`, `Widgets.cs`, `ScadaJson.cs` e, por fim, `contracts.ts`.

## Compilar

Com o SDK do .NET 10 instalado, na pasta da solução:

```
dotnet build
dotnet test
```
