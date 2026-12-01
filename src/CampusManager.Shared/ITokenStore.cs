namespace CampusManager.Shared;

/// <summary>Où l'appli garde le jeton EPREL (jamais le mot de passe). Chaque système a le sien.</summary>
public interface ITokenStore
{
    string? Load();
    void Save(string token);
    void Clear();
}
