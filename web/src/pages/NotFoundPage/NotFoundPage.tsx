/** 404 页面：路由未匹配时展示。 */
import {Button, Card} from '@heroui/react'
import {Link} from 'react-router-dom'

export function NotFoundPage() {
    return (
        <div style={{padding: 24}}>
            <Card>
                <Card.Header>
                    <Card.Title>页面不存在</Card.Title>
                    <Card.Description>该页面不存在。</Card.Description>
                </Card.Header>
                <Card.Footer>
                    <div style={{display: 'flex', gap: 10}}>
                        <Button asChild>
                            <Link to="/sandbox">进入沙盘</Link>
                        </Button>
                        <Button variant="secondary" asChild>
                            <Link to="/db">数据库管理</Link>
                        </Button>
                    </div>
                </Card.Footer>
            </Card>
        </div>
    )
}
