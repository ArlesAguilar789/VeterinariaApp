using System;
using System.Collections.Generic;

namespace VeterinariaApp.Models;

public partial class Pago
{
    public int Id { get; set; }

    public int CitaId { get; set; }

    public decimal MontoTotal { get; set; }

    public string MetodoPago { get; set; } = null!;

    public DateTime? FechaHora { get; set; }

    public int RecepcionistaId { get; set; }

    public virtual Cita Cita { get; set; } = null!;

    public virtual Usuario Recepcionista { get; set; } = null!;
}
