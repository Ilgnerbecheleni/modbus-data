# Arquitetura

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
| `MiniScada.Application` | Casos de uso, motor de leitura, contratos JSON e as interfaces que a Infrastructure implementa | nenhum |
| `MiniScada.Infrastructure` | FluentModbus, bancos de dados, envio de e-mail, arquivo do projeto e CLP simulado | FluentModbus, MailKit, Dapper, Sqlite, SqlClient, MySqlConnector, Npgsql, ProtectedData |
| `MiniScada.Desktop` | Janela, WebView2 e montagem das dependências | WebView2 |
| `MiniScada.Tests` | Regras, contratos, bancos e motor contra um servidor Modbus real | xunit |

As versões ficam em `Directory.Packages.props`, e a versão do .NET em `Directory.Build.props`.

## Onde encontrar cada coisa

| Assunto | Arquivo |
|---|---|
| Cadastro e escala de uma tag | `Domain/Tags/TagConfig.cs` |
| Os widgets | `Domain/Dashboards/Widgets.cs` e `frontend/src/widgets/WidgetView.tsx` |
| Os ícones dos cards | `ProcessIcon` em `Widgets.cs`, `contracts.ts` e `frontend/src/lib/processIcons.ts` |
| Leitura, escrita, pulso e reconexão | `Application/Modbus/ModbusEngine.cs` |
| Prioridade da escrita (`SemaphoreSlim`) | `Application/Modbus/PriorityGate.cs` |
| Float32, Int32 e troca de bytes | `Application/Modbus/RegisterCodec.cs` |
| Interface do banco | `Application/Persistence/IDataRepository.cs` |
| Intervalo e deadband | `Application/Persistence/RecordingFilter.cs` |
| Fila de gravação | `Application/Services/HistorianService.cs` |
| Consulta e exportação do histórico | `Application/Services/HistoryService.cs` |
| Resumo de milhões de pontos para o gráfico | `Application/History/SeriesReducer.cs` |
| Formato do CSV | `Application/History/HistoryCsv.cs` |
| Implementações dos bancos | `Infrastructure/Persistence/` |
| Regra de alerta (limite, histerese) | `Domain/Alerts/AlertRule.cs` |
| Quando o alerta dispara, repete e termina | `Application/Alerts/AlertEvaluator.cs` |
| Fila e novas tentativas de e-mail | `Application/Alerts/AlertService.cs` |
| Envio SMTP | `Infrastructure/Email/MailKitEmailSender.cs` |
| Roteador de mensagens | `Application/Services/BridgeRouter.cs` |
| Janela e WebView2 | `Desktop/MainForm.cs` |
| Montagem das dependências | `Desktop/Program.cs` |
| Arrastar e soltar | `frontend/src/dashboards/DashboardGrid.tsx` |

## O caminho de um comando

1. O operador clica, e `WidgetView.tsx` pede confirmação se o widget exigir.
2. `bridge.ts` envia o JSON; `MainForm` recebe e repassa ao `BridgeRouter`.
3. `ModbusEngine` confere permissão, limites e tipo, e pede a vez no `PriorityGate`.
4. `FluentModbusTransport` escreve no CLP.
5. O resultado vai para a auditoria e volta para a tela, e uma nova leitura mostra o valor real.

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
| `history.query` | Séries resumidas e estatísticas para o gráfico |
| `history.list` | As 500 leituras mais recentes do período |
| `history.export` | Salva em CSV todas as leituras do período |
| `alert.saveEmail`, `alert.testEmail` | Servidor SMTP e e-mail de teste |
| `alert.saveRule`, `alert.deleteRule` | Regras de alerta |
| `audit.list` | Últimos comandos enviados |
| `demo.load` | Carrega a caldeira de exemplo em um projeto vazio |

Eventos: `tag.values`, `connection.status`, `historian.status`, `alert.status` e `log.entry`.

## Decisões que afetam a operação

1. **O C# valida toda escrita**, mesmo que a tela já tenha validado. Valor que não cabe no registrador é recusado, nunca truncado.
2. **O pulso é cronometrado no C#.** Se dependesse da tela, um travamento entre o `1` e o `0` deixaria a saída acionada. Resta o caso de a rede cair no meio do pulso: comandos críticos devem ter o reset também no CLP.
3. **Bit de holding register é somente leitura.** Escrever um bit exigiria ler e regravar a palavra inteira, podendo desfazer uma mudança do CLP. Para comandar, use um coil ou o registrador inteiro.
4. **Valores de 32 bits só são escritos com a função 16**, que envia os dois registradores juntos.
5. **O endereço salvo começa em 0.** O `40001` do manual é o endereço 0; a tela mostrará os dois formatos.
6. **As senhas do banco e do e-mail não vão para a tela** (que recebe apenas `hasPassword`) nem aparecem em log. No disco, ficam cifradas pelo Windows (DPAPI).
7. **Leitura antiga não se passa por atual.** Se a conexão cai, o valor vira `stale` e mantém o horário original.
8. **FluentModbus em vez de NModbus**: seus métodos assíncronos aceitam `CancellationToken`, o que ajuda no timeout e na parada do polling.
9. **Sem conexão, o comando é recusado na hora.** Guardá-lo para depois acionaria o equipamento em um momento inesperado.
10. **Escrita sem confirmação conta como falha**, com o aviso de conferir o estado real: o CLP pode ter recebido o comando.
11. **A chave mostra o valor lido do CLP**, não o clique. Ela só muda de posição quando a leitura confirma.
12. **A auditoria é gravada sempre**, mesmo com o histórico desligado.
13. **Banco fora do ar não para o supervisório.** Os registros esperam na memória (até 50 mil leituras) e são gravados quando ele volta. Se o programa fechar antes disso, eles se perdem.
14. **E-mail que falha espera na fila** (até 200 avisos) e é tentado de novo com intervalos de 30 s a 15 min, para a conta não ser bloqueada por insistência. Avisos acumulados viram uma mensagem só.
15. **Leitura perdida não dispara nem encerra um alerta.** Sem leitura não dá para saber se a condição mudou, e a contagem do tempo de espera recomeça.
16. **O gráfico do histórico é um resumo que preserva picos.** De cada faixa de tempo ficam a primeira, a menor, a maior e a última leitura. A tabela mostra leituras reais, e o CSV leva todas as do período.
17. **Célula vazia no CSV significa sem leitura válida.** Repetir o valor anterior inventaria um dado.

## C# para quem vem do TypeScript

| Neste projeto | Equivalente em TypeScript |
|---|---|
| `record` com `init` | objeto com campos `readonly` |
| `tag with { Gain = 2 }` | `{ ...tag, gain: 2 }` |
| `required` | propriedade sem `?` |
| `double?` | `number \| null` |
| `abstract record WidgetConfig` e filhos | união discriminada por `type` |
| `valor is { } x` | `if (valor != null) { const x = valor }` |
| `IAsyncEnumerable<T>` com `yield return` | `async function*` |
| `out` em `TryToRaw` | devolver `{ ok, raw, error }` |

A diferença principal: os tipos do TypeScript somem ao compilar, e os do C# continuam existindo em execução. Por isso um JSON com `"value": "10"` é recusado na leitura, sem precisar de uma biblioteca como o Zod.

Boa ordem de leitura: `TagConfig.cs`, `IDataRepository.cs`, `Program.cs`, `BridgeRouter.cs` e, por fim, `ModbusEngine.cs`.
