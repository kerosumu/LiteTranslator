using System.Threading;
using System.Threading.Tasks;
using LiteTranslator.Models;

namespace LiteTranslator.Services.Translators;

public interface ITranslatorEngine
{
    string Name { get; }
    Task<TranslationResult> TranslateAsync(string text, AppSettings settings, CancellationToken ct);
}
