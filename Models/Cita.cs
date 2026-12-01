using System;
using System.Collections.Generic;

namespace VeterinariaApp.Models;

public partial class Cita
{
    public int Id { get; set; }

    public int MascotaId { get; set; }

    public int VeterinarioId { get; set; }

    public DateTime FechaHora { get; set; }

    public string? Motivo { get; set; }

    public string? Estado { get; set; }

    public virtual ICollection<CitaServicio> CitaServicios { get; set; } = new List<CitaServicio>();

    public virtual Mascota Mascota { get; set; } = null!;

    public virtual ICollection<Pago> Pagos { get; set; } = new List<Pago>();

    public virtual ICollection<Receta> Receta { get; set; } = new List<Receta>();

    public virtual Veterinario Veterinario { get; set; } = null!;
}
