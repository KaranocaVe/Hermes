import {Card, type CardRootProps} from '@heroui/react'
import clsx from 'clsx'

import styles from '@/shared/ui/HudCard.module.css'

type HudCardProps = CardRootProps & { scrollable?: boolean }

export function HudCard({className, variant = 'transparent', scrollable, ...props}: HudCardProps) {
    return <Card {...props} variant={variant}
                 className={clsx(styles.root, scrollable && styles.scrollable, className)}/>
}
