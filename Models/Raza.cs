using System;
using System.Collections.Generic;

namespace VeterinariaApp.Models;

public partial class Raza
{
    public int Id { get; set; }

    public int EspecieId { get; set; }

    public string Nombre { get; set; } = null!;

    public virtual Especy Especie { get; set; } = null!;

    public virtual ICollection<Mascota> Mascota { get; set; } = new List<Mascota>();
}
