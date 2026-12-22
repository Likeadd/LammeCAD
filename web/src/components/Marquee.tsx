const ITEMS = [
  'IEC 60617',
  '646 symboles',
  'Potentiels calculés',
  'ANSI / NEMA',
  'Folios A3',
  'JIC',
  'Contrôle intégré',
  'ISO 81346',
  'Export PDF · DXF · Excel',
  'Essai gratuit en ligne'
];

export function Marquee() {
  return (
    <div className="marquee" aria-hidden="true">
      <div className="marquee-track">
        {[0, 1].map((copy) => (
          <div className="marquee-group" key={copy}>
            {ITEMS.map((item) => (
              <span className="marquee-item" key={item}>
                <i />
                {item}
              </span>
            ))}
          </div>
        ))}
      </div>
    </div>
  );
}
