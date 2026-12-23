# Mini-Supervisório Modbus TCP

Supervisório (SCADA) para Windows com telas montadas por arrastar e soltar, leitura e comando de CLPs por Modbus TCP e histórico em SQLite, SQL Server, MySQL/MariaDB ou PostgreSQL.

![Tela de operação com a caldeira simulada](docs/operacao.png)

## Executar

Requisitos: Windows 10 ou 11, [SDK do .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) e [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), que já vem no Windows 11. Para abrir no Visual Studio, é preciso a versão 2026; o Visual Studio 2022 não compila projetos para .NET 10.

```
git clone https://github.com/Ilgnerbecheleni/modbus-data
cd modbus-data
dotnet run --project src/MiniScada.Desktop
```

Na primeira abertura, clique em **Carregar demonstração**. O programa liga um CLP simulado e uma tela pronta, sem precisar de equipamento.

## Usar com o seu CLP

1. Em **Conexão**, desligue o CLP simulado, informe IP, porta e Unit ID, e salve.
2. Em **Tags**, cadastre as variáveis. O endereço começa em 0, e a tela mostra o número equivalente do manual.
3. Em **Telas**, clique em **Montar automaticamente** ou crie uma tela do zero.
4. Para guardar o histórico, ligue **Gravar leituras no banco** em **Conexão**.
5. Em **Histórico**, escolha as tags e o período para ver o gráfico e as leituras, e use **Exportar CSV** para abrir no Excel.

As configurações e o banco SQLite ficam em `%LOCALAPPDATA%\MiniScada`.

## Receber alertas por e-mail

1. Em **Alertas**, aba **Servidor SMTP**, informe o servidor, o login e os destinatários, e clique em **Enviar e-mail de teste**.
2. Ligue **Enviar alertas por e-mail** e salve.
3. Na aba **Regras**, crie um alerta: a tag, a condição e quanto tempo esperar antes de avisar.

| Provedor | Servidor | Porta | Observação |
|---|---|---|---|
| Gmail | `smtp.gmail.com` | 587 (STARTTLS) ou 465 (TLS direto) | Exige uma [senha de app](https://support.google.com/accounts/answer/185833) |
| Microsoft 365 | `smtp.office365.com` | 587 (STARTTLS) | A Microsoft está [desativando o login com senha](https://techcommunity.microsoft.com/blog/exchange/updated-exchange-online-smtp-auth-basic-authentication-deprecation-timeline/4489835), e este programa não usa OAuth. Prefira outro servidor. |

Os alertas só funcionam com o programa aberto e conectado ao CLP. Se a conexão com o CLP cair, nenhum e-mail avisa a queda.

> Este programa não substitui intertravamentos e paradas de emergência, que devem existir no CLP e no circuito elétrico.

## Gerar o executável

```
dotnet publish src/MiniScada.Desktop -c Release -r win-x64 --self-contained -o publicado
```

A pasta `publicado` roda em computadores sem o .NET instalado.

## Desenvolver

- **Testes:** `dotnet test tests/MiniScada.Tests`. Os testes de SQLite e Modbus rodam sempre. Para incluir um banco externo, defina `SCADA_TEST_POSTGRESQL`, `SCADA_TEST_MYSQL` ou `SCADA_TEST_SQLSERVER` com `host;porta;banco;usuário;senha` de um banco só de testes.
- **Interface:** fica em `frontend` (React e TypeScript). Depois de alterar, rode `npm install` e `npm run build` nessa pasta. O resultado vai para `src/MiniScada.Desktop/wwwroot`, que faz parte do repositório para o programa rodar sem Node.js.
- **Ícone:** os desenhos são `frontend/src/assets/app-icon.svg` e `app-icon-small.svg` (16 a 24 px). O Windows usa `src/MiniScada.Desktop/app.ico`, que precisa ser gerado de novo se os desenhos mudarem.
- **Arquitetura:** veja [ARQUITETURA.md](ARQUITETURA.md).
