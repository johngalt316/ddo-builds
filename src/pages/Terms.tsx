import { Link } from 'react-router-dom';
import text from '../../tools/unbalanced-probe/TERMS.txt?raw';
import styles from './Home.module.css';

const [title, ...sections] = text.trim().split(/\r?\n\r?\n/);

export function Terms() {
  return (
    <article className={styles.page}>
      <div className={styles.terms}>
        <h1>{title}</h1>
        {sections.map(section => {
          const [heading, ...lines] = section.split(/\r?\n/);
          return (
            <section key={heading}>
              <h2>{heading}</h2>
              <p>{lines.join(' ')}</p>
            </section>
          );
        })}
        <Link to="/">Back to the Unbalanced download</Link>
      </div>
    </article>
  );
}
