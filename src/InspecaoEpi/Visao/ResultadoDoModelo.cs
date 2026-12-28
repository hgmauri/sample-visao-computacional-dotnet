using System.ComponentModel;

namespace InspecaoEpi.Visao;

// Formato que o modelo é obrigado a devolver (structured output com JSON Schema).
// As descrições viram parte do schema e ajudam o modelo tanto quanto o prompt.

[Description("Resultado da inspeção de EPI em uma foto")]
public sealed record ResultadoDoModelo(
    [property: Description("Qualidade da foto para inspecionar EPI")] QualidadeDaImagem Qualidade,
    [property: Description("Por que a qualidade não é boa; vazio quando é boa")] string? MotivoDaQualidade,
    [property: Description("Uma entrada por pessoa visível na foto")] IReadOnlyList<PessoaDetectada> Pessoas,
    [property: Description("Confiança geral na análise, de 0 a 1")] double Confianca,
    [property: Description("Observação curta sobre a cena, sem descrever ou identificar pessoas")] string? Observacoes);

public sealed record PessoaDetectada(
    [property: Description("Número sequencial da pessoa, começando em 1, da esquerda para a direita")] int Numero,
    [property: Description("Retângulo da pessoa em pixels da imagem original")] Caixa Caixa,
    StatusDoEpi Capacete,
    [property: Description("Colete refletivo ou camisa de alta visibilidade")] StatusDoEpi Colete,
    [property: Description("Óculos de proteção ou máscara de solda")] StatusDoEpi Oculos,
    StatusDoEpi Luvas);

[Description("Retângulo em pixels: X e Y são o canto superior esquerdo")]
public sealed record Caixa(int X, int Y, int Largura, int Altura);

public enum StatusDoEpi
{
    Presente,
    Ausente,

    /// <summary>A parte do corpo não aparece (de costas, cortada, encoberta). Não é o mesmo que ausente.</summary>
    NaoVisivel,
}

public enum QualidadeDaImagem
{
    Boa,
    Escura,
    Desfocada,
    Obstruida,
}
