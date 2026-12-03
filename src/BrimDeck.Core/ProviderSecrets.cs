namespace BrimDeck.Core;

public interface IProviderSecrets
{
    string Read(Guid instanceId);
    void Write(Guid instanceId, string secret);
    void Delete(Guid instanceId);
}
