using System;
using System.Collections.Generic;

namespace VeterinariaApp.Models;

public partial class Medicamento
{
    public int Id { get; set; }

    public string Nombre { get; set; } = null!;

    public string? Presentacion { get; set; }

    public decimal Precio { get; set; }

    public virtual ICollection<Receta> Receta { get; set; } = new List<Receta>();
}
