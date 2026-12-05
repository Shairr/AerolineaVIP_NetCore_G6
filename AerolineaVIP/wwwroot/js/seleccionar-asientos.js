//********************************************
// Interacción del mapa de cabina Embraer Phenom 300E (Pantalla 8: SeleccionarAsientos)
//********************************************
(function () {
    "use strict";

    var contenedor = document.getElementById("contenedorSeleccionAsientos");
    if (!contenedor) {
        return;
    }

    var precioUnitario = parseFloat(contenedor.getAttribute("data-precio") || "0");
    var inputHidden = document.getElementById("inputAsientosSeleccionados");
    var lblAsientos = document.getElementById("textoAsientosElegidos");
    var lblTotal = document.getElementById("textoTotalEstimado");
    var btnContinuar = document.getElementById("btnContinuarPasajeros");
    var botones = document.querySelectorAll(".asiento-boton[data-estado='DISPONIBLE']");

    if (!inputHidden || !lblAsientos || !lblTotal || !btnContinuar) {
        return;
    }

    var seleccionados = new Set((inputHidden.value || "").split(",").filter(Boolean));

    function actualizarUI() {
        var lista = Array.from(seleccionados);
        inputHidden.value = lista.join(",");
        lblAsientos.textContent = lista.length > 0 ? lista.join(", ") + " (" + lista.length + ")" : "Ninguno";
        lblTotal.textContent = "$ " + (lista.length * precioUnitario).toFixed(2);
        btnContinuar.disabled = lista.length === 0;
    }

    botones.forEach(function (btn) {
        btn.addEventListener("click", function () {
            var codigo = btn.getAttribute("data-codigo");
            if (!codigo) {
                return;
            }
            var subtexto = btn.querySelector(".asiento-subtexto");
            if (seleccionados.has(codigo)) {
                seleccionados.delete(codigo);
                btn.classList.remove("asiento-seleccionado");
                if (subtexto) subtexto.textContent = "Libre";
            } else if (seleccionados.size < 7) {
                seleccionados.add(codigo);
                btn.classList.add("asiento-seleccionado");
                if (subtexto) subtexto.textContent = "Elegido";
            }
            actualizarUI();
        });
    });

    actualizarUI();
})();
//********************************************
