using System;

namespace Trazal.Core
{
    /// <summary>Confirmación de quien decide modificar un programa ya fijado.</summary>
    public sealed class ProgramEdit
    {
        public string Author { get; set; } = "";
        public string Reason { get; set; } = "";
    }

    /// <summary>Registro permanente de un cambio al programa fijado. No se edita ni se elimina.</summary>
    public sealed class ProgramChange
    {
        public const int MaxAuthor = 400, MaxAction = 60, MaxDetail = 1000, MaxReason = 300, MaxPerWork = 2000;
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string WorkId { get; set; }
        public DateTime At { get; set; } = DateTime.UtcNow;
        public string Author { get; set; } = "";
        public string Action { get; set; } = "";
        public string Detail { get; set; } = "";
        public string Reason { get; set; } = "";
        public DateTime LocalTime => At.ToLocalTime();

        public void Validate()
        {
            Rules.Required(Author, "Usuario", MaxAuthor);
            Rules.Required(Action, "Cambio", MaxAction);
            if ((Detail ?? "").Length > MaxDetail || (Reason ?? "").Length > MaxReason)
                throw new ArgumentException("El detalle o el motivo del cambio es demasiado largo.");
        }
    }
}
