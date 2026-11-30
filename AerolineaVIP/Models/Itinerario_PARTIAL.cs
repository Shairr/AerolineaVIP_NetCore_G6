//********************************************
// Clase parcial, lógica de negocio y Metadata: Itinerario
//********************************************
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP.Models
{
    [ModelMetadataType(typeof(ItinerarioMetadata))]
    public partial class Itinerario
    {
        // Campos auxiliares para seleccionar vuelos de los tramos en Create/Edit
        [BsonIgnore]
        public List<string> vuelosSeleccionados { get; set; } = new();

        [BsonIgnore, ValidateNever]
        public List<Vuelo> VuelosDetallados { get; set; } = new();

        [BsonIgnore, ValidateNever]
        public int CantidadTramos => tramos?.Count ?? 0;

        [BsonIgnore, ValidateNever]
        public string ClaseEstado => estado == "ACTIVO" ? "bg-success" : "bg-secondary";

        // Valida continuidad de aeropuertos y escala mínima (DP-03 / DP-10 / RF-052)
        public static string? ValidarContinuidadTramos(List<Vuelo> vuelosOrdenados)
        {
            if (vuelosOrdenados.Count == 0)
            {
                return "Un itinerario debe contener al menos un tramo de vuelo.";
            }

            for (int i = 0; i < vuelosOrdenados.Count - 1; i++)
            {
                var actual = vuelosOrdenados[i];
                var siguiente = vuelosOrdenados[i + 1];

                if (actual.ruta.destino.codigoIATA != siguiente.ruta.origen.codigoIATA)
                {
                    return $"Continuidad inválida entre tramo {i + 1} ({actual.RutaTexto}) y tramo {i + 2} ({siguiente.RutaTexto}): el destino debe coincidir con el origen siguiente.";
                }

                var llegadaActual = actual.fechaOperacion.Date.Add(TimeSpan.Parse(actual.frecuencia.horaLlegada));
                var salidaSiguiente = siguiente.fechaOperacion.Date.Add(TimeSpan.Parse(siguiente.frecuencia.horaSalida));

                if ((salidaSiguiente - llegadaActual).TotalMinutes < 45)
                {
                    return $"Escala insuficiente entre tramo {i + 1} y tramo {i + 2}: el tiempo mínimo de conexión es de 45 minutos (DP-10).";
                }
            }

            return null;
        }
    }

    public class ItinerarioMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [Display(Name = "Referencia")]
        [Required(ErrorMessage = "La referencia del itinerario es obligatoria.")]
        [StringLength(30, MinimumLength = 3)]
        public string referencia { get; set; } = default!;

        [Display(Name = "Nombre descriptivo")]
        [Required(ErrorMessage = "El nombre del itinerario es obligatorio.")]
        [StringLength(150, MinimumLength = 4)]
        public string nombre { get; set; } = default!;

        [Display(Name = "Estado")]
        [Required(ErrorMessage = "El estado es obligatorio.")]
        public string estado { get; set; } = default!;

        [ValidateNever]
        public List<TramoItinerario> tramos { get; set; } = new();
    }
}
//********************************************
