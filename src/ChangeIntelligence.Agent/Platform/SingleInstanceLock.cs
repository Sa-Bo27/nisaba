namespace ChangeIntelligence.Agent.Platform;

/// <summary>
/// Garantit qu'un seul agent utilise un dossier de données : fichier <c>agent.lock</c> ouvert en exclusif
/// (FileShare.None) tant que l'agent tourne. Le système libère le verrou si le processus s'arrête
/// brutalement, il n'y a donc jamais de verrou orphelin.
/// </summary>
/// <remarks>
/// Préféré à un mutex nommé : il protège exactement le dossier de données (y compris pour un même
/// utilisateur dans deux sessions), fonctionne à l'identique sous Windows et macOS, et n'a pas
/// l'affinité de thread d'un Mutex, incompatible avec un Main asynchrone.
/// </remarks>
public sealed class SingleInstanceLock : IDisposable
{
    private readonly FileStream _stream;

    private SingleInstanceLock(FileStream stream) => _stream = stream;

    /// <returns>Le verrou, ou null si un autre agent le détient déjà.</returns>
    public static SingleInstanceLock? TryAcquire(string lockFilePath)
    {
        try
        {
            var stream = new FileStream(lockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            stream.SetLength(0);
            stream.Write(System.Text.Encoding.ASCII.GetBytes(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            stream.Flush();
            return new SingleInstanceLock(stream);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            // Sous Windows, un fichier en cours de suppression par l'instance précédente.
            return null;
        }
    }

    public void Dispose() => _stream.Dispose();
}
