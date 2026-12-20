using AiArena.Providers;

namespace AiArena.Providers.Tests;

public class NewProvidersTests
{
    [Theory]
    [InlineData("xai", "XAI_API_KEY", "grok-4")]
    [InlineData("meta", "LLAMA_API_KEY", "Llama-4-Maverick-17B-128E-Instruct-FP8")]
    [InlineData("alibaba", "DASHSCOPE_API_KEY", "qwen-plus")]
    public void A_provider_with_its_key_builds_its_models(string provider, string variable, string model)
    {
        var previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, "test");
            Assert.True(ChatModelFactory.HasKey(provider));
            var built = new ChatModelFactory(new HttpClient(), PricingCatalog.CreateDefault()).Create($"{provider}:{model}");
            Assert.Equal((provider, model), (built.Provider, built.Model));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
        }
    }

    [Fact]
    public void Microsoft_needs_the_address_of_its_resource_too()
    {
        var (key, endpoint) = (Environment.GetEnvironmentVariable("AZURE_AI_API_KEY"), Environment.GetEnvironmentVariable("AZURE_AI_ENDPOINT"));
        try
        {
            Environment.SetEnvironmentVariable("AZURE_AI_API_KEY", "test");
            Environment.SetEnvironmentVariable("AZURE_AI_ENDPOINT", null);
            Assert.False(ChatModelFactory.HasKey("microsoft"));

            Environment.SetEnvironmentVariable("AZURE_AI_ENDPOINT", "https://arena.services.ai.azure.com/");
            Assert.True(ChatModelFactory.HasKey("microsoft"));
            Assert.Equal("https://arena.services.ai.azure.com/openai/v1", ChatModelFactory.MicrosoftBaseUrl);
            Assert.Equal("microsoft", new ChatModelFactory(new HttpClient(), PricingCatalog.CreateDefault()).Create("microsoft:phi-5").Provider);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AZURE_AI_API_KEY", key);
            Environment.SetEnvironmentVariable("AZURE_AI_ENDPOINT", endpoint);
        }
    }
}
