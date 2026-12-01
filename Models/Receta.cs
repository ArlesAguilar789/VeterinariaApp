using System;
using System.Collections.Generic;

namespace VeterinariaApp.Models;

public partial class Receta
{
    public int Id { get; set; }

    public int CitaId { get; set; }

    public int MedicamentoId { get; set; }

    public string Dosis { get; set; } = null!;

    public int DuracionDias { get; set; }

    public virtual Cita Cita { get; set; } = null!;

    public virtual Medicamento Medicamento { get; set; } = null!;
}
