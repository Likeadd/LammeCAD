// Comparaison détaillée Gratuit (en ligne) / Pro (Windows), affichée dans les tarifs.
export const COMPARE: { label: string; browser: string; desktop: string }[] = [
  { label: 'Symboles', browser: '646 symboles', desktop: '646 symboles' },
  { label: 'Folios', browser: 'Jusqu’à 50 folios A3', desktop: 'Folios illimités, formats personnalisés' },
  { label: 'Câblage', browser: 'Oui', desktop: 'Oui' },
  { label: 'Renvois bobine / contacts', browser: 'Oui', desktop: 'Oui' },
  { label: 'Repérage et numérotation', browser: 'À la main', desktop: 'Automatiques' },
  { label: 'Potentiels', browser: '—', desktop: 'Calculés' },
  {
    label: 'Contrôle',
    browser: '—',
    desktop: 'Règles complètes : câbles, tensions, implantation'
  },
  { label: 'Schémas types', browser: '12 circuits câblés', desktop: '12 circuits, plus vos macros' },
  { label: 'Listes', browser: 'Nomenclature, borniers, câbles et fils à l’écran', desktop: 'Éditables et exportables' },
  { label: 'Projets', browser: 'JSON, sauvegarde du navigateur', desktop: '.vcad, modèles, macros, révisions' },
  { label: 'Rapports', browser: '—', desktop: '16 modèles : PDF, Excel, CSV' },
  { label: 'Import', browser: 'JSON', desktop: 'DXF, Excel, .seexpprj' },
  { label: 'Export', browser: 'PDF A3, PNG, JSON', desktop: 'PDF vectoriel, DXF, Excel, CSV' },
  { label: 'Installation', browser: 'Aucune', desktop: 'Windows 10 / 11' }
];

export function CompareTable() {
  return (
    <details className="compare-details">
      <summary>
        Comparer Gratuit et Pro en détail <span aria-hidden="true">+</span>
      </summary>
      <div className="app-compare-scroll">
        <table className="app-compare">
          <caption className="sr-only">
            Comparaison des fonctions entre la version gratuite en ligne et l’offre Pro sous Windows
          </caption>
          <thead>
            <tr>
              <th scope="col">Fonction</th>
              <th scope="col">
                <span className="compare-tag">Gratuit</span> En ligne
              </th>
              <th scope="col">
                <span className="compare-tag dark">Pro</span> Windows
              </th>
            </tr>
          </thead>
          <tbody>
            {COMPARE.map((row) => (
              <tr key={row.label}>
                <th scope="row">{row.label}</th>
                <td data-label="Gratuit">{row.browser}</td>
                <td data-label="Pro">{row.desktop}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </details>
  );
}
