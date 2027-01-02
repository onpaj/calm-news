// The numbers here describe Thresholds.cs, TopicPreferences.cs, TriagePrompt.cs, CategorySections.cs and DigestStep.cs. Change them together.

export const SIGNIFICANCE_HELP = (
  <>
    <p>Jak velký dopad na společnost musí událost mít, aby se ti ukázala. Každá dostane známku 0–10:</p>
    <ul>
      <li>2 = běžná nehoda nebo výrok politika</li>
      <li>5 = návrh zákona, který změní daně, nebo velké propouštění</li>
      <li>8 = schválená důchodová reforma nebo začátek války</li>
    </ul>
    <p>Vyšší hodnota: méně zpráv, jen ty zásadní.</p>
    <p>Nižší hodnota: víc zpráv, i drobnějších.</p>
  </>
)

export const SENSATIONALISM_HELP = (
  <>
    <p>Jak moc smí titulky přehánět proti tomu, co se opravdu stalo:</p>
    <ul>
      <li>0 = čistě věcné</li>
      <li>5 = zjevné přikrášlení</li>
      <li>10 = clickbait bez obsahu</li>
    </ul>
    <p>Vyšší hodnota: projdou i události s křiklavými titulky. Na 10 se podle senzace nevyřazuje nic.</p>
    <p>Nižší hodnota: zůstanou jen věcně podané. Může tak zmizet i důležitá událost, o které média píšou přehnaně.</p>
  </>
)

export const NEGATIVITY_HELP = (
  <>
    <p>Kolik smrti, násilí, ztrát a konfliktů smí zpráva obsahovat. 0 = nic negativního, 10 = nejvíc.</p>
    <p>Vyšší hodnota: víc špatných zpráv. Na 10 se podle negativity nevyřazuje nic.</p>
    <p>Nižší hodnota: méně špatných zpráv.</p>
    <p>Události s významností 6,5 a víc tímhle limitem projdou vždycky, aby ti neuniklo nic zásadního.</p>
  </>
)

export const CATEGORIES_HELP = (
  <>
    <p>Tažením za úchyt vpravo určíš, v jakém pořadí kategorie v přehledu a v e-mailu půjdou za sebou. Když na úchyt jen klepneš, nabídne posun o místo i na začátek nebo na konec.</p>
    <p>Jak snadno se do přehledu dostanou události z dané kategorie. Rozhoduje hlavní kategorie události.</p>
    <ul>
      <li>Skrýt = neukáže se nic, ani zásadní události</li>
      <li>Méně = jen významnější události než jinde</li>
      <li>Běžně = platí nejnižší významnost, jak je nastavená nahoře</li>
      <li>Více = projdou i méně významné události</li>
    </ul>
    <p>Příklad: při nejnižší významnosti 5 stačí u „Více“ asi 4, u „Méně“ je potřeba aspoň 7,1.</p>
    <p>Když nejnižší významnost nastavíš nad 7, znamená „Méně“ totéž co „Skrýt“.</p>
  </>
)

export const LEARNED_HELP = (
  <>
    <p>Témata, která přehled zná z tvých voleb „Více takových“ a „Méně takových“ u událostí.</p>
    <p>Každá volba posune témata události o jeden stupeň, nejvýš o šest na každou stranu. Šest stupňů působí stejně jako Méně nebo Více u kategorie.</p>
    <p>Méně: událost s tím tématem musí být významnější, aby se ukázala. Události s významností od 6,5 tahle volba neskryje.</p>
    <p>Více: ukážou se i méně významné události s tím tématem.</p>
  </>
)

export const DIGEST_HELP = (
  <>
    <p>Jednou denně ti přijdou nejvýš 3 události z každé kategorie, o kterých se psalo za posledních 24 hodin a které prošly nastavením nahoře. Kategorie jdou v pořadí, které máš nastavené. Uvnitř kategorie jsou první události s významností od 6,5, od nejvýznamnější. Pořadí ostatních určuje významnost a tvoje volby „Více takových“ a „Méně takových“.</p>
    <p>E-mail odejde po zvolené hodině pražského času. Co už ti jednou přišlo, znovu se neposílá, a když není co poslat, nepřijde nic.</p>
  </>
)
