import styles from './Participation.module.css';

export function Participation({value}:{value?:string|null}){
  const label=value==='solo'?'Solo':value==='party'?'Party':'Group unknown';
  return <span className={styles.badge} data-kind={value} aria-label={'Group: '+label}>{label}</span>;
}
