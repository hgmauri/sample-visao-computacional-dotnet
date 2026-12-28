using System.ClientModel.Primitives;
using Azure.Identity;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;

namespace InspecaoEpi.Infra;

/// <summary>Microsoft Foundry com Entra ID: nenhuma chave de API no código ou no appsettings.</summary>
public static class Foundry
{
#pragma warning disable OPENAI001
    public static IChatClient CriarChat(string endpoint, string deployment) =>
        new ChatClient(
            deployment,
            new BearerTokenPolicy(new DefaultAzureCredential(), "https://ai.azure.com/.default"),
            new OpenAIClientOptions { Endpoint = new Uri(new Uri(endpoint), "openai/v1/") })
        .AsIChatClient();
#pragma warning restore OPENAI001
}
