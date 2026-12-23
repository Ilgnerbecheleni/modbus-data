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

> Este programa não substitui intertravamentos e paradas de emergência, que devem existir no CLP e no circuito elétrico.

## Gerar o executável

```
dotnet publish src/MiniScada.Desktop -c Release -r win-x64 --self-contained -o publicado
```

A pasta `publicado` roda em computadores sem o .NET instalado.

## Desenvolver

- **Testes:** `dotnet test tests/MiniScada.Tests`. Os testes de SQLite e Modbus rodam sempre. Para incluir um banco externo, defina `SCADA_TEST_POSTGRESQL`, `SCADA_TEST_MYSQL` ou `SCADA_TEST_SQLSERVER` com `host;porta;banco;usuário;senha` de um banco só de testes.
- **Interface:** fica em `frontend` (React e TypeScript). Depois de alterar, rode `npm install` e `npm run build` nessa pasta. O resultado vai para `src/MiniScada.Desktop/wwwroot`, que faz parte do repositório para o programa rodar sem Node.js.
- **Arquitetura:** veja [ARQUITETURA.md](ARQUITETURA.md).
