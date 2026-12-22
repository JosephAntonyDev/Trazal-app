using System;
using Trazal.Core;

namespace Trazal.Desktop
{
    public sealed partial class ShellViewModel
    {
        // Nombre del perfil y correo de la cuenta; ambos viajan en el historial de la obra.
        private string EditAuthor()
        {
            var email = accountSession?.Current?.Email;
            if (string.IsNullOrWhiteSpace(email)) email = profile.Email;
            var name = profile.FullName;
            if (string.IsNullOrWhiteSpace(email)) return name;
            return name == "" ? email.Trim() : name + " (" + email.Trim() + ")";
        }

        /// <summary>
        /// Con el programa en borrador continúa directo. Si está fijado, pregunta antes y entrega quién confirma
        /// para que el cambio quede en el historial. Cancelar regresa a la ventana anterior sin perder lo escrito.
        /// </summary>
        internal void ConfirmProgramEdit(Work work, Action<ProgramEdit> proceed)
        {
            if (!store.IsFrozen(work.Id)) { proceed(null); return; }
            var previous = Dialog;
            var author = EditAuthor();
            var e = new Editor
            {
                Section = "TRAZAL / PROGRAMA FIJADO",
                Title = "¿Seguro que deseas editar el programa fijado?",
                SaveLabel = "Sí, editar programa",
                SummaryText = "Vas a cambiar lo planeado de «" + work.Title + "», no el avance real. El historial guardará "
                    + (author == "" ? "quién hizo el cambio" : "a " + author) + ", el día y la hora.",
                Help = "Para registrar trabajo ejecutado usa Avance real. El historial se actualiza solo cuando guardas un cambio; puedes consultarlo al final de Programa de obra.",
                ShowRequiredLegend = author == ""
            };
            if (author == "")
                e.Add("author", "¿Quién hace el cambio? *", max: 180, placeholder: "Nombre y apellido",
                    help: "Completa Mi perfil para no volver a escribirlo.");
            e.Add("reason", "Motivo del cambio (opcional)", max: ProgramChange.MaxReason, placeholder: "Ej. El cliente autorizó más volumen", isMultiline: true);
            e.Configure(
                () =>
                {
                    if (author == "" && e.Value("author") == "")
                        throw new ArgumentException("Escribe quién hace el cambio para guardarlo en el historial.");
                },
                () =>
                {
                    Dialog = previous;
                    try { proceed(new ProgramEdit { Author = author == "" ? e.Value("author") : author, Reason = e.Value("reason") }); }
                    catch (Exception ex)
                    {
                        if (Dialog != null) Dialog.SetServerError(ex.Message);
                        else Status = "No se completó la operación: " + ex.Message;
                    }
                },
                () => Dialog = previous,
                false);
            Dialog = e;
        }
    }
}
