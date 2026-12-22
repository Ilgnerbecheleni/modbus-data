namespace MiniScada.Domain.Common;

/// <summary>Problema em um campo, pronto para a tela destacar o input correspondente.</summary>
public sealed record ValidationError(string Field, string Message);
