namespace LammeCAD.Application.Documents;

/// <summary>Modification refusée : le projet est ouvert en lecture seule (<see cref="ProjectDocument.IsReadOnly"/>). Rien n'a été écrit.</summary>
public sealed class DocumentReadOnlyException : InvalidOperationException
{
    public DocumentReadOnlyException(string operation)
        : base($"projet en lecture seule : « {operation} » refusé") => Operation = operation;

    /// <summary>Nom de l'opération refusée (nom de transaction).</summary>
    public string Operation { get; }
}
