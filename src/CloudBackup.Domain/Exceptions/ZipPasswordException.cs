namespace CloudBackup.Domain.Exceptions;

/// <summary>O ZIP tem senha e nenhuma senha conhecida abriu.</summary>
public sealed class ZipPasswordException(string message) : BackupExecutionException(message);
